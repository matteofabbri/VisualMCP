using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Snitch.Storage;

namespace Snitch.Planning;

/// <summary>
/// Brings a board that an older build kept in SQLite into the folder: <c>board.db</c>, the board's own
/// file since the stores were split per domain, or before that the four <c>board_*</c> tables inside
/// <c>visualmcp.db</c>. It runs the first time a session opens a store's folder: the rows are read by
/// column name, every card and every note becomes a file, the counts are checked, and only then is the
/// database let go of — <c>board.db</c> is renamed <c>board.db.migrated</c> and kept, the legacy tables
/// are dropped from the main store.
/// </summary>
/// <remarks>
/// A marker file says an import is under way. It is written before the first card and removed after
/// the last check, so a process that dies in between leaves a folder that cannot be told from a whole
/// one — and the next session reads the database again over it instead of trusting it.
/// </remarks>
internal static class LegacyBoardImport
{
    /// <summary>The stores this process has already looked at: the check is cheap, but not free, and once is enough.</summary>
    private static readonly ConcurrentDictionary<string, byte> Checked = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Tables = ["board_item", "board_comment", "board_history", "board_memory"];

    /// <summary>Looks for a board in SQLite under the folder's store and, when there is one, brings it over.</summary>
    public static void RunOnce(BoardFolder folder)
    {
        var store = Path.GetDirectoryName(folder.Root);
        if (string.IsNullOrWhiteSpace(store) || !Checked.TryAdd(store, 0)) return;

        var board = Path.Combine(store, "board.db");
        if (File.Exists(board))
        {
            Import(folder, board, retire: true);
            return;
        }

        // Before the board had a file of its own, its tables lived in the main store.
        var main = Path.Combine(store, "visualmcp.db");
        if (File.Exists(main) && Holds(main)) Import(folder, main, retire: false);
    }

    private static void Import(BoardFolder folder, string database, bool retire)
    {
        if (File.Exists(folder.ImportMarker))
        {
            // A previous run stopped before the end: what is in the folder may be only part of the board.
            folder.Clear();
        }
        else if (folder.HoldsAnything())
        {
            // The files are there; only letting go of the database was left undone.
            Retire(database, retire);
            return;
        }

        var (cards, notes, nextId) = Read(database);

        File.WriteAllText(folder.ImportMarker,
            "The board is being brought over from SQLite. Delete nothing in this folder until this file is gone." +
            Environment.NewLine);

        try
        {
            folder.WriteImported(cards.Cast<BoardEntry>().Concat(notes), nextId);

            // Counted while the database is still whole: a file that did not land is not a board.
            var cardFiles = Directory.GetFiles(folder.CardsDirectory, "*.md").Length;
            var noteFiles = Directory.GetFiles(folder.NotesDirectory, "*.md").Length;
            if (cardFiles != cards.Count || noteFiles != notes.Count)
                throw new BoardFileException(
                    $"Only {cardFiles} of {cards.Count} card(s) and {noteFiles} of {notes.Count} note(s) were written.");
        }
        catch
        {
            // The marker stays, so the next session starts over from the database.
            throw;
        }

        File.Delete(folder.ImportMarker);
        Retire(database, retire);
    }

    /// <summary>
    /// Lets go of the database once its board is in the folder: the file is renamed rather than
    /// deleted — the copy a person can still open — and the tables inside the main store are dropped.
    /// </summary>
    private static void Retire(string database, bool retire)
    {
        if (!retire)
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
            connection.Open();
            using (var busy = connection.CreateCommand())
            {
                busy.CommandText = "PRAGMA busy_timeout=5000;";
                busy.ExecuteNonQuery();
            }

            VisualMcpStoreDomain.DropLegacyTables(connection, Tables);
            return;
        }

        foreach (var sidecar in new[] { database + "-wal", database + "-shm" }) TryDelete(sidecar);
        File.Move(database, database + ".migrated", overwrite: true);
    }

    private static (List<CardEntry> Cards, List<NoteEntry> Notes, int NextId) Read(string database)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();

        var cards = new List<CardEntry>();
        var comments = new Dictionary<int, List<CommentEntry>>();
        var history = new Dictionary<int, List<HistoryEntry>>();

        if (Exists(connection, "board_item"))
        {
            Query(connection, "SELECT * FROM board_item ORDER BY id", row => cards.Add(new CardEntry
            {
                Id = row.Int("id"),
                Title = row.Text("title") ?? string.Empty,
                Description = row.Text("description"),
                Status = row.Text("status") ?? "backlog",
                Priority = row.Text("priority") ?? "medium",
                Labels = Labels(row.Text("labels")),
                Assignee = row.Text("assignee"),
                Position = row.Int("position"),
                CreatedAt = row.Time("created_at"),
                UpdatedAt = row.Time("updated_at"),
            }));

            if (Exists(connection, "board_comment"))
                Query(connection, "SELECT * FROM board_comment ORDER BY id", row =>
                {
                    if (!comments.TryGetValue(row.Int("item_id"), out var list)) comments[row.Int("item_id")] = list = [];
                    list.Add(new CommentEntry(row.Int("id"), row.Text("author"), row.Text("body") ?? string.Empty, row.Time("created_at")));
                });

            if (Exists(connection, "board_history"))
                Query(connection, "SELECT * FROM board_history ORDER BY id", row =>
                {
                    if (!history.TryGetValue(row.Int("item_id"), out var list)) history[row.Int("item_id")] = list = [];
                    list.Add(new HistoryEntry(row.Text("field") ?? string.Empty, row.Text("old_value"), row.Text("new_value"), row.Time("at")));
                });
        }

        // A comment or a change that names a card the board no longer has goes with the card.
        foreach (var card in cards)
        {
            if (comments.TryGetValue(card.Id, out var list)) card.Comments.AddRange(list);
            if (history.TryGetValue(card.Id, out var entries)) card.History.AddRange(entries);
        }

        var notes = new List<NoteEntry>();
        if (Exists(connection, "board_memory"))
        {
            var rows = new List<(int Id, string Topic, string Body, string Kind, List<string> Labels, bool Pinned, string? Source, long? SupersededBy, DateTimeOffset UpdatedAt)>();

            Query(connection, "SELECT * FROM board_memory ORDER BY id", row => rows.Add((
                row.Int("id"),
                row.Text("topic") ?? string.Empty,
                row.Text("body") ?? string.Empty,
                row.Text("kind") ?? "fact",
                Labels(row.Text("labels")),
                row.Flag("pinned"),
                row.Text("source"),
                row.Long("superseded_by"),
                row.Time("updated_at"))));

            // One file per topic. Its versions are numbered in the order they were written; the row with
            // no successor is the current one, -1 a topic that was forgotten (nothing current).
            foreach (var group in rows.GroupBy(row => row.Topic, StringComparer.Ordinal))
            {
                var ordered = group.ToList();
                var hasCurrent = ordered.Any(row => row.SupersededBy is null);
                var current = ordered.LastOrDefault(row => row.SupersededBy is null);
                var superseded = ordered.Where(row => !hasCurrent || row.Id != current.Id).ToList();

                var note = new NoteEntry
                {
                    Topic = group.Key,
                    Body = hasCurrent ? current.Body : string.Empty,
                    Kind = hasCurrent ? current.Kind : "fact",
                    Labels = hasCurrent ? current.Labels : [],
                    Pinned = hasCurrent && current.Pinned,
                    Source = hasCurrent ? current.Source : null,
                    Version = superseded.Count + (hasCurrent ? 1 : 0),
                    UpdatedAt = (hasCurrent ? current : ordered[^1]).UpdatedAt,
                    Forgotten = !hasCurrent,
                };

                note.History.AddRange(superseded.Select((row, index) => new NoteVersion(
                    index + 1, row.Body, row.Kind, row.Labels, row.Pinned, row.Source, row.UpdatedAt)));
                notes.Add(note);
            }
        }

        // The sequence the database kept is what keeps a deleted card's id from coming back.
        var nextId = (cards.Count == 0 ? 0 : cards.Max(card => card.Id)) + 1;
        if (Exists(connection, "sqlite_sequence"))
            Query(connection, "SELECT seq FROM sqlite_sequence WHERE name = 'board_item'", row =>
                nextId = Math.Max(nextId, (int)(row.Long("seq") ?? 0) + 1));

        return (cards, notes, nextId);
    }

    private static bool Holds(string database)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        return Exists(connection, "board_item");
    }

    private static bool Exists(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void Query(SqliteConnection connection, string sql, Action<Row> read)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read()) read(new Row(reader));
    }

    /// <summary>The labels as every store spelled them: a comma-separated string.</summary>
    private static List<string> Labels(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _ = exception;
        }
    }

    /// <summary>
    /// One row of a legacy table, read by column NAME: a table an older model wrote may hold its
    /// columns in another order, and a positional read would land values in the wrong ones.
    /// </summary>
    private readonly struct Row
    {
        private readonly SqliteDataReader _reader;
        private readonly Dictionary<string, int> _ordinals;

        public Row(SqliteDataReader reader)
        {
            _reader = reader;
            _ordinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++) _ordinals[reader.GetName(index)] = index;
        }

        private object? Value(string column) =>
            _ordinals.TryGetValue(column, out var ordinal) && !_reader.IsDBNull(ordinal) ? _reader.GetValue(ordinal) : null;

        public string? Text(string column) => Value(column)?.ToString();

        public int Int(string column, int fallback = 0) =>
            Value(column) is { } value ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : fallback;

        /// <summary>A whole number that may be absent — the column is nullable and null means something.</summary>
        public long? Long(string column) =>
            Value(column) is { } value ? Convert.ToInt64(value, CultureInfo.InvariantCulture) : null;

        public bool Flag(string column) => Value(column) is { } value && Convert.ToInt64(value, CultureInfo.InvariantCulture) != 0;

        public DateTimeOffset Time(string column) =>
            DateTimeOffset.TryParse(Text(column), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var value)
                ? value
                : DateTimeOffset.UnixEpoch;
    }
}
