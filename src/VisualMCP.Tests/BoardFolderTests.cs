using System.Text.Json;
using Microsoft.Data.Sqlite;
using Snitch.Planning;
using Snitch.Storage;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The board as files: one Markdown file per card under <c>.visualMCP/board/cards/</c>, one per note
/// under <c>memory/</c>. These tests go through the service the tools call and then look at the
/// folder — what a card is written as, what a hand-edited file does to the next operation, the files
/// a broken file is left alone beside, the lock two sessions take in turn, and the board an older
/// build kept in SQLite becoming files.
/// </summary>
public sealed class BoardFolderTests
{
    private static (FakeWorkspace Workspace, BoardService Board, string Folder) NewBoard()
    {
        var workspace = FakeWorkspace.Create(("C.cs", "internal class C { }"));
        var board = new BoardService(new VisualMcpStore(workspace));
        return (workspace, board, Path.Combine(workspace.RootDirectory, ".visualMCP", "board"));
    }

    private static string Card(string folder, int id) =>
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "cards"), $"{id}-*.md"));

    private static string Note(string folder, string topic) => Path.Combine(folder, "memory", topic + ".md");

    [Fact]
    public async Task ACardIsAFileTheNextServiceReadsBack()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var added = ResultAssert.Wire(await board.AddAsync(
            "Wire docker logs", "Show the last 200 lines", "todo", "high", ["docker", "api"], "agent"));
        var id = added.GetProperty("id").GetInt32();

        var file = Card(folder, id);
        Assert.Equal($"{id}-wire-docker-logs.md", Path.GetFileName(file));

        var text = File.ReadAllText(file);
        Assert.StartsWith("---\nid: 1\n", text, StringComparison.Ordinal);
        Assert.Contains("title: Wire docker logs\n", text, StringComparison.Ordinal);
        Assert.Contains("status: todo\n", text, StringComparison.Ordinal);
        Assert.Contains("labels: [\"docker\",\"api\"]\n", text, StringComparison.Ordinal);
        Assert.Contains("assignee: agent\n", text, StringComparison.Ordinal);
        Assert.Contains("\n---\nShow the last 200 lines\n", text, StringComparison.Ordinal);
        Assert.Contains("<!-- visualmcp:history -->\n- ", text, StringComparison.Ordinal);
        Assert.EndsWith(" · created · null → \"todo\"\n", text, StringComparison.Ordinal);

        // Nothing is cached: another service over the same workspace reads what was written.
        var other = new BoardService(new VisualMcpStore(workspace));
        var shown = ResultAssert.Wire(await other.ShowAsync(id));
        Assert.Equal("Wire docker logs", shown.GetProperty("item").GetProperty("title").GetString());
        Assert.Single(shown.GetProperty("history").EnumerateArray());
    }

    [Fact]
    public async Task AHandWrittenCardIsPartOfTheBoard()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        Directory.CreateDirectory(Path.Combine(folder, "cards"));
        await File.WriteAllTextAsync(Path.Combine(folder, "cards", "7-by-hand.md"), """
            ---
            id: 7
            title: Written by hand
            status: in_progress
            priority: low
            labels: docs, api
            assignee: matteo
            position: 0
            created: 2026-01-02T03:04:05.0000000+00:00
            updated: 2026-01-03T03:04:05.0000000+00:00
            ---
            A description typed in an editor.
            """);

        var list = ResultAssert.Wire(await board.ListAsync(null, null, null, null, null));
        var card = Assert.Single(list.GetProperty("items").EnumerateArray());

        Assert.Equal(7, card.GetProperty("id").GetInt32());
        Assert.Equal("Written by hand", card.GetProperty("title").GetString());
        Assert.Equal("in_progress", card.GetProperty("status").GetString());
        Assert.Equal("low", card.GetProperty("priority").GetString());
        Assert.Equal("A description typed in an editor.", card.GetProperty("description").GetString());
        Assert.Equal("matteo", card.GetProperty("assignee").GetString());
        Assert.Equal("2026-01-02T03:04:05.0000000+00:00", card.GetProperty("createdAt").GetString());
        Assert.Equal(["docs", "api"], card.GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ToArray());

        // The next card takes the id after it, and the hand-made file is not renamed by the save.
        var added = ResultAssert.Wire(await board.AddAsync("After it", null, null, null, null, null));
        Assert.Equal(8, added.GetProperty("id").GetInt32());
        Assert.True(File.Exists(Path.Combine(folder, "cards", "7-by-hand.md")));
    }

    [Fact]
    public async Task AHandEditedDescriptionIsWhatTheNextOperationSees()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var first = ResultAssert.Wire(await board.AddAsync("First", "the original text", "backlog", null, null, null))
            .GetProperty("id").GetInt32();
        var second = ResultAssert.Wire(await board.AddAsync("Second", "untouched", "todo", null, null, null))
            .GetProperty("id").GetInt32();

        // An edit in the editor: the body, a new key in the frontmatter, CRLF line endings, extra blank lines.
        var secondFile = Card(folder, second);
        var edited = File.ReadAllText(secondFile)
            .Replace("untouched", "changed by hand")
            .Replace("priority: medium", "priority: medium\nestimate: 3h")
            .Replace("\n", "\r\n") + "\r\n";
        await File.WriteAllTextAsync(secondFile, edited);

        var shown = ResultAssert.Wire(await board.ShowAsync(second));
        Assert.Equal("changed by hand", shown.GetProperty("item").GetProperty("description").GetString());

        // A change to another card leaves this file byte for byte as the editor left it…
        ResultAssert.Succeeded(await board.MoveAsync(first, "done", null));
        Assert.Equal(edited, File.ReadAllText(secondFile));

        // …and a change to THIS card keeps the key the format does not know.
        ResultAssert.Succeeded(await board.CommentAsync(second, "a comment", "agent"));
        var rewritten = File.ReadAllText(Card(folder, second));
        Assert.Contains("estimate: 3h\n", rewritten, StringComparison.Ordinal);
        Assert.Contains("changed by hand\n", rewritten, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", rewritten, StringComparison.Ordinal);
        Assert.Contains("### 1 · agent · ", rewritten, StringComparison.Ordinal);
        Assert.Contains("\nchanged by hand\n<!-- visualmcp:comments -->\n", rewritten, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFileThatIsNotACardIsReportedAndLeftAlone()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var good = ResultAssert.Wire(await board.AddAsync("Good card", null, "todo", null, null, null))
            .GetProperty("id").GetInt32();

        var broken = Path.Combine(folder, "cards", "broken.md");
        var twin = Path.Combine(folder, "cards", "9-twin.md");
        var odd = Path.Combine(folder, "cards", "5-odd.md");
        await File.WriteAllTextAsync(broken, "This is not a card: no frontmatter at all.\n");
        await File.WriteAllTextAsync(twin, $"---\nid: {good}\ntitle: Twin of the first\nstatus: todo\n---\n");
        await File.WriteAllTextAsync(odd, "---\nid: 5\ntitle: Odd column\nstatus: in progress\npriority: low\n---\n");

        var list = await board.ListAsync(null, null, null, null, null);
        ResultAssert.Succeeded(list);

        var wire = ResultAssert.Wire(list);
        // The broken file and the twin are left out; the odd card is listed, only the columns skip it.
        Assert.Equal(2, wire.GetProperty("count").GetInt32());
        var problems = wire.GetProperty("problems").EnumerateArray().Select(problem => problem.GetString()!).ToList();
        Assert.Contains(problems, problem => problem.StartsWith("cards/broken.md", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("cards/9-twin.md", StringComparison.Ordinal) && problem.Contains($"#{good}", StringComparison.Ordinal));
        Assert.Contains(problems, problem => problem.Contains("cards/5-odd.md", StringComparison.Ordinal) && problem.Contains("not a column", StringComparison.Ordinal));

        var columns = ResultAssert.Wire(await board.BoardAsync()).GetProperty("columns");
        Assert.Equal(1, columns.EnumerateArray().Sum(column => column.GetProperty("count").GetInt32()));

        // A write goes on around them and leaves them exactly where they were.
        await board.AddAsync("Another card", null, null, null, null, null);
        await board.DeleteAsync(good);
        Assert.True(File.Exists(broken));
        Assert.True(File.Exists(twin));
        Assert.True(File.Exists(odd));
    }

    [Fact]
    public async Task ADeletedCardSIdIsNotGivenToTheNextOne()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var first = ResultAssert.Wire(await board.AddAsync("Gone soon", null, null, null, null, null)).GetProperty("id").GetInt32();
        ResultAssert.Succeeded(await board.DeleteAsync(first));
        Assert.Empty(Directory.GetFiles(Path.Combine(folder, "cards")));

        var second = ResultAssert.Wire(await board.AddAsync("Next one", null, null, null, null, null)).GetProperty("id").GetInt32();
        Assert.Equal(first + 1, second);
        Assert.Contains("\"nextId\": " + (second + 1), File.ReadAllText(Path.Combine(folder, "board.json")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RenamingACardRenamesItsFile()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var id = ResultAssert.Wire(await board.AddAsync("Old name", null, null, null, null, null)).GetProperty("id").GetInt32();
        Assert.Equal($"{id}-old-name.md", Path.GetFileName(Card(folder, id)));

        ResultAssert.Succeeded(await board.UpdateAsync(id, "A new name — with punctuation!", null, null, null, null));

        var renamed = Card(folder, id);
        Assert.Equal($"{id}-a-new-name-with-punctuation.md", Path.GetFileName(renamed));
        Assert.Single(Directory.GetFiles(Path.Combine(folder, "cards")));
    }

    [Fact]
    public async Task ANoteKeepsItsSupersededVersionsInItsFile()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        await board.RememberAsync("routing", "The board is the plan.", "fact", ["board"], false, "source-a#1");
        await board.RememberAsync("routing", "The board is the plan; notes are history.", "decision", ["board"], pinned: true, "source-b#2");

        var text = File.ReadAllText(Note(folder, "routing"));
        Assert.Contains("topic: routing\n", text, StringComparison.Ordinal);
        Assert.Contains("kind: decision\n", text, StringComparison.Ordinal);
        Assert.Contains("pinned: true\n", text, StringComparison.Ordinal);
        Assert.Contains("version: 2\n", text, StringComparison.Ordinal);
        Assert.Contains("source: source-b#2\n", text, StringComparison.Ordinal);
        Assert.Contains("\n---\nThe board is the plan; notes are history.\n", text, StringComparison.Ordinal);
        Assert.Contains("<!-- visualmcp:history -->\n## 1 · ", text, StringComparison.Ordinal);
        Assert.Contains(" · fact · [\"board\"] · false · \"source-a#1\"\nThe board is the plan.\n", text, StringComparison.Ordinal);

        // Forgetting moves the current version under the history and leaves nothing current.
        ResultAssert.Succeeded(await board.ForgetAsync("routing"));
        var forgotten = File.ReadAllText(Note(folder, "routing"));
        Assert.Contains("forgotten: true\n", forgotten, StringComparison.Ordinal);
        Assert.Contains("## 2 · ", forgotten, StringComparison.Ordinal);
        Assert.Equal(0, ResultAssert.Wire(await board.RecallAsync("routing", null, null, null, false, 10)).GetProperty("count").GetInt32());

        // Writing the topic again continues the numbering.
        await board.RememberAsync("routing", "Back again.", "fact", null, false, null);
        Assert.Contains("version: 3\n", File.ReadAllText(Note(folder, "routing")), StringComparison.Ordinal);
        Assert.Equal(3, ResultAssert.Wire(await board.RecallAsync("routing", null, null, null, false, 10))
            .GetProperty("items")[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task ABodyWithTheReservedMarkerLineIsRefused()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var error = ResultAssert.Error(await board.AddAsync("Marker", "before\n<!-- visualmcp:comments -->\nafter", null, null, null, null));

        Assert.Contains("reserved line", error, StringComparison.Ordinal);
        Assert.Empty(Directory.Exists(Path.Combine(folder, "cards")) ? Directory.GetFiles(Path.Combine(folder, "cards")) : []);
    }

    [Fact]
    public async Task ASecondSessionWaitsForTheFirstToLeaveTheFolder()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        await board.AddAsync("Held", null, null, null, null, null);

        // Another process holding the board: the lock file is open and cannot be shared.
        using var held = new FileStream(Path.Combine(folder, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var waiting = board.ListAsync(null, null, null, null, null);
        await Task.Delay(250);
        Assert.False(waiting.IsCompleted);

        held.Dispose();
        var list = await waiting;
        ResultAssert.Succeeded(list);
        Assert.Equal(1, ResultAssert.Wire(list).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task AFolderHeldForTooLongIsAnErrorNotAHang()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        await board.AddAsync("Held", null, null, null, null, null);

        using var held = new FileStream(Path.Combine(folder, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var list = await board.ListAsync(null, null, null, null, null);

        Assert.Contains("Another process is using the board", ResultAssert.Error(list), StringComparison.Ordinal);
        Assert.Equal(folder, ResultAssert.Wire(list).GetProperty("folder").GetString());
    }

    // ── the board an older build kept in SQLite ──────────────────────────────

    /// <summary>The tables the SQLite board had, as the model generated them.</summary>
    private const string LegacyBoardSchema = """
        CREATE TABLE board_item (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NOT NULL,
            description TEXT NULL,
            status TEXT NOT NULL,
            priority TEXT NOT NULL,
            labels TEXT NULL,
            assignee TEXT NULL,
            position INTEGER NOT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        CREATE TABLE board_comment (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            item_id INTEGER NOT NULL,
            author TEXT NULL,
            body TEXT NOT NULL,
            created_at TEXT NOT NULL
        );
        CREATE TABLE board_history (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            item_id INTEGER NOT NULL,
            field TEXT NOT NULL,
            old_value TEXT NULL,
            new_value TEXT NULL,
            at TEXT NOT NULL
        );
        CREATE TABLE board_memory (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            topic TEXT NOT NULL,
            body TEXT NOT NULL,
            kind TEXT NOT NULL,
            labels TEXT NULL,
            pinned INTEGER NOT NULL,
            source TEXT NULL,
            superseded_by INTEGER NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );
        """;

    private static void Execute(string database, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static bool HasTable(string database, string table)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt64(command.ExecuteScalar()) > 0;
    }

    [Fact]
    public async Task ALegacyBoardDatabaseBecomesFilesAndIsKeptBesideThem()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var store = Path.Combine(workspace.RootDirectory, ".visualMCP");
        Directory.CreateDirectory(store);
        var database = Path.Combine(store, "board.db");
        Execute(database, LegacyBoardSchema + """

            INSERT INTO board_item (id, title, description, status, priority, labels, assignee, position, created_at, updated_at) VALUES
                (1, 'Togliere i lock', 'Usa ConcurrentQueue.

            Con un riferimento a `engine`.', 'done', 'high', 'engine,concurrency', 'altra sessione', 0,
                 '2026-10-29 17:31:56.4201028+00:00', '2026-11-19 11:04:22.2120183+00:00'),
                (2, 'Replace Task&lt;object&gt;', NULL, 'in_progress', 'medium', NULL, 'zcode', 0,
                 '2026-11-01T09:00:00.0000000+00:00', '2026-11-02T09:00:00.0000000+00:00');
            INSERT INTO board_comment (item_id, author, body, created_at) VALUES
                (1, 'agent', 'moved to done: everything is green', '2026-11-19 11:04:22.2120183+00:00'),
                (1, 'matteo', 'bene', '2026-11-19 12:00:00.0000000+00:00'),
                (99, 'agent', 'a comment whose card is gone', '2026-11-01 12:00:00.0000000+00:00');
            INSERT INTO board_history (item_id, field, old_value, new_value, at) VALUES
                (1, 'created', NULL, 'todo', '2026-10-29 17:31:56.4201028+00:00'),
                (1, 'status', 'todo', 'done', '2026-11-19 11:04:22.2120183+00:00');
            INSERT INTO board_memory (id, topic, body, kind, labels, pinned, source, superseded_by, created_at, updated_at) VALUES
                (1, 'routing', 'The first wording.', 'fact', NULL, 0, 'a.md#1', 2, '2026-10-30 10:00:00.0000000+00:00', '2026-10-30 10:00:00.0000000+00:00'),
                (2, 'routing', 'The current wording.', 'decision', 'hook,board', 1, 'a.md#2', NULL, '2026-10-31 10:00:00.0000000+00:00', '2026-10-31 10:00:00.0000000+00:00'),
                (3, 'obsolete', 'Retired long ago.', 'fact', NULL, 0, NULL, -1, '2026-10-01 10:00:00.0000000+00:00', '2026-10-05 10:00:00.0000000+00:00');
            UPDATE sqlite_sequence SET seq = 8 WHERE name = 'board_item';
            """);

        var brief = await board.BriefAsync(14);
        ResultAssert.Succeeded(brief);
        Assert.False(ResultAssert.Wire(brief).TryGetProperty("problems", out var problems), problems.ToString());

        // The database is let go of only once its board is in the folder — and it is kept, renamed.
        Assert.False(File.Exists(database));
        Assert.True(File.Exists(database + ".migrated"));
        Assert.False(File.Exists(Path.Combine(folder, ".importing-from-sqlite")));

        // Cards: every field, both timestamp spellings the old store wrote, the comments with their authors.
        var first = ResultAssert.Wire(await board.ShowAsync(1));
        var item = first.GetProperty("item");
        Assert.Equal("Togliere i lock", item.GetProperty("title").GetString());
        Assert.Equal("Usa ConcurrentQueue.\n\nCon un riferimento a `engine`.", item.GetProperty("description").GetString());
        Assert.Equal("done", item.GetProperty("status").GetString());
        Assert.Equal(["engine", "concurrency"], item.GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ToArray());
        Assert.Equal("altra sessione", item.GetProperty("assignee").GetString());
        Assert.Equal("2026-10-29T17:31:56.4201028+00:00", item.GetProperty("createdAt").GetString());
        Assert.Equal("2026-11-19T11:04:22.2120183+00:00", item.GetProperty("updatedAt").GetString());
        Assert.Equal(2, item.GetProperty("commentCount").GetInt32());

        var comments = first.GetProperty("comments").EnumerateArray().ToList();
        Assert.Equal(2, comments.Count);
        Assert.Equal("moved to done: everything is green", comments[0].GetProperty("body").GetString());
        Assert.Equal("2026-11-19T11:04:22.2120183+00:00", comments[0].GetProperty("createdAt").GetString());
        Assert.Equal("matteo", comments[1].GetProperty("author").GetString());

        var history = first.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(2, history.Count);
        Assert.Equal("status", history[1].GetProperty("field").GetString());
        Assert.Equal("todo", history[1].GetProperty("from").GetString());
        Assert.Equal("done", history[1].GetProperty("to").GetString());

        var cardText = File.ReadAllText(Card(folder, 1));
        Assert.Contains("title: Togliere i lock\n", cardText, StringComparison.Ordinal);
        Assert.Contains("### 2 · matteo · 2026-11-19T12:00:00.0000000+00:00\nbene\n", cardText, StringComparison.Ordinal);
        Assert.Contains(" · status · \"todo\" → \"done\"\n", cardText, StringComparison.Ordinal);

        // Notes: the current version, the superseded one under the history, the forgotten topic with none.
        var routing = ResultAssert.Wire(await board.RecallAsync("routing", null, null, null, false, 10));
        var note = Assert.Single(routing.GetProperty("items").EnumerateArray());
        Assert.Equal("The current wording.", note.GetProperty("body").GetString());
        Assert.Equal(2, note.GetProperty("id").GetInt32());
        Assert.True(note.GetProperty("pinned").GetBoolean());
        Assert.Equal("a.md#2", note.GetProperty("source").GetString());
        var routingText = File.ReadAllText(Note(folder, "routing"));
        Assert.Contains("## 1 · 2026-10-30T10:00:00.0000000+00:00 · fact · [] · false · \"a.md#1\"\nThe first wording.\n", routingText, StringComparison.Ordinal);

        Assert.Equal(0, ResultAssert.Wire(await board.RecallAsync("obsolete", null, null, null, false, 10)).GetProperty("count").GetInt32());
        Assert.Contains("forgotten: true\n", File.ReadAllText(Note(folder, "obsolete")), StringComparison.Ordinal);

        // The sequence the database kept: the next card does not take an id a deleted card had.
        var added = ResultAssert.Wire(await board.AddAsync("After the import", null, null, null, null, null));
        Assert.Equal(9, added.GetProperty("id").GetInt32());

        // A second service over the same workspace sees the imported board and retires nothing again.
        var other = new BoardService(new VisualMcpStore(workspace));
        Assert.Equal(3, ResultAssert.Wire(await other.BoardAsync()).GetProperty("itemCount").GetInt32());
    }

    [Fact]
    public async Task ALegacyBoardInTheMainStoreIsBroughtOverAndItsTablesDropped()
    {
        var (workspace, board, folder) = NewBoard();
        using var _ = workspace;

        var store = Path.Combine(workspace.RootDirectory, ".visualMCP");
        Directory.CreateDirectory(store);
        var database = Path.Combine(store, "visualmcp.db");
        Execute(database, LegacyBoardSchema + """

            INSERT INTO board_item (title, status, priority, position, created_at, updated_at)
            VALUES ('Kept card', 'todo', 'medium', 0, '2026-01-01T00:00:00.0000000+00:00', '2026-01-01T00:00:00.0000000+00:00');
            INSERT INTO board_memory (topic, body, kind, pinned, created_at, updated_at)
            VALUES ('kept-note', 'the note survives', 'fact', 0, '2026-01-01T00:00:00.0000000+00:00', '2026-01-01T00:00:00.0000000+00:00');
            """);

        var list = ResultAssert.Wire(await board.ListAsync(null, null, null, null, null));

        Assert.Equal("Kept card", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("title").GetString());
        Assert.Equal("the note survives", File.ReadAllText(Note(folder, "kept-note")).Split("\n---\n")[1].Trim());

        // The rows moved, not copied: the main file holds no board table any more, and the file itself stays.
        Assert.False(HasTable(database, "board_item"));
        Assert.False(HasTable(database, "board_memory"));
        Assert.True(File.Exists(database));
    }

    [Fact]
    public async Task ALegacyTableWithShuffledColumnsKeepsItsValuesWithTheRightOnes()
    {
        var (workspace, board, _) = NewBoard();
        using var _ = workspace;

        var store = Path.Combine(workspace.RootDirectory, ".visualMCP");
        Directory.CreateDirectory(store);
        var database = Path.Combine(store, "board.db");
        // A real older model held its columns in another order; the values must land in the fields
        // they were written into, not in today's positions.
        Execute(database, """
            CREATE TABLE board_item (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                priority    TEXT NOT NULL,
                description TEXT NULL,
                labels      TEXT NULL,
                assignee    TEXT NULL,
                position    INTEGER NOT NULL,
                created_at  TEXT NOT NULL,
                updated_at  TEXT NOT NULL,
                status      TEXT NOT NULL,
                title       TEXT NOT NULL
            );
            INSERT INTO board_item (title, status, priority, position, labels, created_at, updated_at)
            VALUES ('Shuffled card', 'review', 'high', 3, 'x,y', '2026-01-01T00:00:00.0000000+00:00', '2026-01-01T00:00:00.0000000+00:00');
            """);

        var card = Assert.Single(ResultAssert.Wire(await board.ListAsync(null, null, null, null, null))
            .GetProperty("items").EnumerateArray());

        Assert.Equal("Shuffled card", card.GetProperty("title").GetString());
        Assert.Equal("review", card.GetProperty("status").GetString());
        Assert.Equal("high", card.GetProperty("priority").GetString());
        Assert.Equal(3, card.GetProperty("position").GetInt32());
        Assert.Equal(["x", "y"], card.GetProperty("labels").EnumerateArray().Select(label => label.GetString()).ToArray());
    }
}
