using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace Snitch.Planning;

/// <summary>
/// The board's folder — <c>board/</c> in the project's assistant folder, which <see cref="BoardLocation"/>
/// picks — and the session every board operation runs in. <see cref="OpenAsync"/> takes the folder (a lock file other processes honour,
/// then a gate this process honours) and hands out a <see cref="BoardSession"/> that reads the cards
/// and the notes when they are first asked for, and whose <c>SaveChanges</c> writes back what the
/// operation changed.
/// </summary>
/// <remarks>
/// <para>
/// Layout: <c>cards/&lt;id&gt;-&lt;title slug&gt;.md</c>, one file per card; <c>memory/&lt;topic&gt;.md</c>,
/// one file per note; <c>board.json</c>, the manifest — the format version and the next free card id,
/// so a deleted card's id is never given again; <c>.lock</c>, the lock file; <c>.gitignore</c>, which keeps
/// the lock and the temporaries out of a repository that tracks the board. <see cref="BoardText"/> owns
/// what the files say.
/// </para>
/// <para>
/// Nothing is cached: every session reads the folder again, so a file edited by hand — or by another
/// process — is what the next operation sees. A file that cannot be read as part of the board is
/// skipped and reported in the session's <see cref="BoardSession.Problems"/>, never deleted, and the
/// rest of the board answers.
/// </para>
/// </remarks>
internal sealed class BoardFolder
{
    /// <summary>The manifest's format version: a folder written by another format is not this one.</summary>
    private const int Format = 1;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>One gate per folder on this machine: the operations of one process take it in turn.</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.OrdinalIgnoreCase);

    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LockRetry = TimeSpan.FromMilliseconds(25);

    /// <summary>The folder at <paramref name="root"/>, for the workspace whose store is <paramref name="store"/>.</summary>
    public BoardFolder(string root, string store)
    {
        Root = root;
        Store = store;
    }

    /// <summary>The workspace's <c>.visualMCP</c> directory: where older builds kept the board.</summary>
    internal string Store { get; }

    /// <summary>The board folder itself.</summary>
    public string Root { get; }

    public string CardsDirectory => Path.Combine(Root, "cards");

    public string NotesDirectory => Path.Combine(Root, "memory");

    public string ManifestPath => Path.Combine(Root, "board.json");

    /// <summary>The file that says a legacy import is under way: a folder that has it is not to be trusted.</summary>
    internal string ImportMarker => Path.Combine(Root, ".importing-from-sqlite");

    private string LockPath => Path.Combine(Root, ".lock");

    private string IgnorePath => Path.Combine(Root, ".gitignore");

    /// <summary>Where a card belongs: its id first, so the folder sorts like the board, then its title.</summary>
    public string CardPath(CardEntry card) => Path.Combine(CardsDirectory, BoardText.CardFileName(card.Id, card.Title));

    /// <summary>Where a note belongs: its topic, which is a slug already.</summary>
    public string NotePath(string topic) => Path.Combine(NotesDirectory, BoardText.NoteFileName(topic));

    /// <summary>Takes the folder and opens a session in it; dispose the session to give it back.</summary>
    public async Task<BoardSession> OpenAsync()
    {
        var gate = Gates.GetOrAdd(Root, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);

        FileStream? fileLock = null;
        try
        {
            Directory.CreateDirectory(Root);
            fileLock = await TakeLockAsync().ConfigureAwait(false);

            if (!File.Exists(IgnorePath)) File.WriteAllText(IgnorePath, ".gitignore\n.lock\n*.tmp.*\n", Utf8);

            // A board an older build kept in the store moves here: its files first, then the one in SQLite.
            var old = new BoardFolder(Path.Combine(Store, BoardLocation.FolderName), Store);
            await StoreBoardMove.RunAsync(old, this).ConfigureAwait(false);
            LegacyBoardImport.RunOnce(this);

            var session = new BoardSession(this, gate, fileLock);
            foreach (var other in OtherBoards(old))
                session.Problems.Add($"{other}: a second board, which is not read; this project's board is {Root}. " +
                                     "Move over the cards worth keeping, then delete it. If it comes back, a server " +
                                     "of an older build is still running.");
            return session;
        }
        catch
        {
            fileLock?.Dispose();
            gate.Release();
            throw;
        }
    }

    private IEnumerable<string> OtherBoards(BoardFolder old)
    {
        if (old.HoldsAnything()) yield return old.Root;
        foreach (var other in BoardLocation.Others(Path.GetDirectoryName(Store)!, Root)) yield return other;
    }

    /// <summary>
    /// One note, read on its own: the check a caller makes before deciding to open the folder at all
    /// (the start-up memory import asks this of every note it holds). Null when there is no such note
    /// or the file cannot be read — the caller then goes through a session, which reports the problem.
    /// </summary>
    public NoteEntry? TryReadNote(string topic)
    {
        var path = NotePath(topic);
        try
        {
            return File.Exists(path)
                ? BoardText.ReadNote(File.ReadAllText(path), Path.GetFileName(path), File.GetLastWriteTimeUtc(path), path)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// The folder's lock file, held for the whole session: another process that wants the board waits
    /// here (up to <see cref="LockTimeout"/>) instead of reading half a write. The operating system
    /// lets go of it when a process dies, so a crash leaves no stale lock behind.
    /// </summary>
    internal async Task<FileStream> TakeLockAsync()
    {
        var deadline = DateTime.UtcNow + LockTimeout;
        while (true)
        {
            try
            {
                return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(LockRetry).ConfigureAwait(false);
            }
            catch (IOException)
            {
                throw new BoardFileException(
                    $"Another process is using the board (its lock file stayed busy for {LockTimeout.TotalSeconds:0} s).");
            }
        }
    }

    /// <summary>
    /// Every card in the folder, in file order. A file that is not a card is a problem, not a card; a
    /// card whose id another file already holds loses. Only the files of the cards read go into
    /// <paramref name="files"/>: those are the ones a save may replace or remove.
    /// </summary>
    internal List<CardEntry> LoadCards(List<string> problems, HashSet<string> files)
    {
        var cards = new List<CardEntry>();

        foreach (var path in Markdown(CardsDirectory))
        {
            var name = "cards/" + Path.GetFileName(path);
            try
            {
                var card = BoardText.ReadCard(File.ReadAllText(path), name, File.GetLastWriteTimeUtc(path), path);

                if (cards.Any(existing => existing.Id == card.Id))
                {
                    problems.Add($"{name}: card #{card.Id} is already held by another file, so this file is ignored.");
                    continue;
                }

                if (!BoardService.Statuses.Contains(card.Status, StringComparer.Ordinal))
                    problems.Add($"{name}: '{card.Status}' is not a column — board_list shows the card, the columns do not.");

                cards.Add(card);
                files.Add(path);
            }
            catch (BoardFileException exception)
            {
                problems.Add(exception.Message);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {exception.Message}");
            }
        }

        return cards;
    }

    /// <summary>Every note in the folder, in file order; same rules as <see cref="LoadCards"/>.</summary>
    internal List<NoteEntry> LoadNotes(List<string> problems, HashSet<string> files)
    {
        var notes = new List<NoteEntry>();

        foreach (var path in Markdown(NotesDirectory))
        {
            var name = "memory/" + Path.GetFileName(path);
            try
            {
                var note = BoardText.ReadNote(File.ReadAllText(path), name, File.GetLastWriteTimeUtc(path), path);

                if (notes.Any(existing => string.Equals(existing.Topic, note.Topic, StringComparison.OrdinalIgnoreCase)))
                {
                    problems.Add($"{name}: the topic '{note.Topic}' is already held by another file, so this file is ignored.");
                    continue;
                }

                notes.Add(note);
                files.Add(path);
            }
            catch (BoardFileException exception)
            {
                problems.Add(exception.Message);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{name}: {exception.Message}");
            }
        }

        return notes;
    }

    /// <summary>The <c>.md</c> files of a directory, by name; nothing when the directory does not exist.</summary>
    private static IEnumerable<string> Markdown(string directory) =>
        Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.md").Order(StringComparer.Ordinal)
            : [];

    /// <summary>Whether the folder already holds a board: a card, a note or a manifest.</summary>
    internal bool HoldsAnything() => HoldsBoard(Root);

    /// <summary>Whether <paramref name="root"/> is a folder that holds a board.</summary>
    internal static bool HoldsBoard(string root) =>
        File.Exists(Path.Combine(root, "board.json")) || HasEntries(Path.Combine(root, "cards")) || HasEntries(Path.Combine(root, "memory"));

    private static bool HasEntries(string directory) =>
        Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any();

    /// <summary>Removes what an emptied folder still has — the lock, the ignore file — and the folder, if nothing else is in it.</summary>
    internal void RemoveEmpty()
    {
        TryDelete(LockPath);
        TryDelete(IgnorePath);
        try
        {
            if (!Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories).Any()) Directory.Delete(Root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _ = exception; /* best-effort: an empty folder left behind is not a board */
        }
    }

    /// <summary>Removes every card, note and the manifest: what a legacy import starts over from.</summary>
    internal void Clear()
    {
        foreach (var directory in new[] { CardsDirectory, NotesDirectory })
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var path in Directory.EnumerateFileSystemEntries(directory)) TryDelete(path);
        }

        TryDelete(ManifestPath);
    }

    /// <summary>Writes a whole board at once — the legacy import's output — manifest included.</summary>
    internal void WriteImported(IEnumerable<BoardEntry> entries, int nextId)
    {
        var writes = entries.Select(entry => (
            Path: entry is CardEntry card ? CardPath(card) : NotePath(((NoteEntry)entry).Topic),
            Text: entry is CardEntry ? BoardText.WriteCard((CardEntry)entry) : BoardText.WriteNote((NoteEntry)entry))).ToList();

        Commit(writes, []);
        WriteManifest(nextId);

        foreach (var (entry, write) in entries.Zip(writes))
        {
            entry.File = write.Path;
            entry.Text = write.Text;
        }
    }

    /// <summary>The next free card id the manifest remembers; 1 for a folder without one.</summary>
    internal int ReadNextCardId()
    {
        if (!File.Exists(ManifestPath)) return 1;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(ManifestPath));
            if (document.RootElement.TryGetProperty("nextId", out var next) && next.TryGetInt32(out var value) && value > 0)
                return value;
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            _ = exception;
        }

        return 1;
    }

    /// <summary>The manifest, written the way every other file of the folder is.</summary>
    internal void WriteManifest(int nextId)
    {
        var text = "{\n  \"format\": " + Format + ",\n  \"nextId\": " + nextId + "\n}\n";
        Commit([(ManifestPath, text)], []);
    }

    /// <summary>
    /// Writes every file through a temporary beside it and moves it into place, so a reader — another
    /// process, an editor — never sees half a card. The moves come after all the writes: a failure
    /// while staging leaves the folder as it was.
    /// </summary>
    internal void Commit(IReadOnlyList<(string Path, string Text)> writes, IReadOnlyList<string> deletes)
    {
        if (writes.Count == 0 && deletes.Count == 0) return;

        Directory.CreateDirectory(CardsDirectory);
        Directory.CreateDirectory(NotesDirectory);

        var staged = new List<(string Temporary, string Target)>(writes.Count);
        try
        {
            foreach (var (path, text) in writes)
            {
                var temporary = path + ".tmp." + Environment.ProcessId;
                File.WriteAllText(temporary, text, Utf8);
                staged.Add((temporary, path));
            }

            foreach (var (temporary, target) in staged) File.Move(temporary, target, overwrite: true);
            staged.Clear();
        }
        finally
        {
            // Whatever was not moved is not part of the folder.
            foreach (var (temporary, _) in staged) TryDelete(temporary);
        }

        foreach (var path in deletes) TryDelete(path);
    }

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
}

/// <summary>
/// One operation's view of the board folder: the cards and the notes as the files hold them, the
/// problems met while reading them, and the save that writes the changes back. It owns the folder
/// until it is disposed — one session at a time, in one process or across them.
/// </summary>
internal sealed class BoardSession : IDisposable
{
    private readonly BoardFolder _folder;
    private readonly SemaphoreSlim _gate;
    private readonly FileStream _fileLock;

    private readonly HashSet<string> _cardFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _noteFiles = new(StringComparer.OrdinalIgnoreCase);

    private List<CardEntry>? _cards;
    private List<NoteEntry>? _notes;
    private int _nextCardId;
    private bool _nextCardIdChanged;
    private bool _disposed;

    internal BoardSession(BoardFolder folder, SemaphoreSlim gate, FileStream fileLock)
    {
        _folder = folder;
        _gate = gate;
        _fileLock = fileLock;
        Problems = [];
        _nextCardId = folder.ReadNextCardId();
    }

    public BoardFolder Folder => _folder;

    /// <summary>The files that could not be read as part of the board; the operation went on without them.</summary>
    public List<string> Problems { get; }

    /// <summary>The cards, read the first time an operation asks for them.</summary>
    public List<CardEntry> Cards
    {
        get
        {
            if (_cards is null)
            {
                _cards = _folder.LoadCards(Problems, _cardFiles);

                // A card the manifest does not know about (a file made by hand) raises the next id.
                var highest = _cards.Count == 0 ? 0 : _cards.Max(card => card.Id) + 1;
                if (highest > _nextCardId)
                {
                    _nextCardId = highest;
                    _nextCardIdChanged = true;
                }
            }

            return _cards;
        }
    }

    /// <summary>The notes, read the first time an operation asks for them.</summary>
    public List<NoteEntry> Notes => _notes ??= _folder.LoadNotes(Problems, _noteFiles);

    /// <summary>The id the next card takes; never one a deleted card had, as long as the manifest survives.</summary>
    public int NextCardId
    {
        get
        {
            // The cards raise the id past a file the manifest does not know, so they are read first.
            _ = Cards;
            return _nextCardId;
        }
        set
        {
            _nextCardId = value;
            _nextCardIdChanged = true;
        }
    }

    /// <summary>
    /// Writes what changed: an entry whose rendering differs from the one it was read as, at the path
    /// its id and title give it. An entry the operation did not touch keeps its file byte for byte,
    /// and the file of a removed card is removed.
    /// </summary>
    public void SaveChanges()
    {
        var writes = new List<(string Path, string Text, BoardEntry Entry)>();
        var deletes = new List<string>();

        if (_cards is not null)
        {
            Collect(_cards, _cardFiles, entry => _folder.CardPath((CardEntry)entry), entry => BoardText.WriteCard((CardEntry)entry), writes, deletes);
        }

        if (_notes is not null)
        {
            Collect(_notes, _noteFiles, entry => _folder.NotePath(((NoteEntry)entry).Topic), entry => BoardText.WriteNote((NoteEntry)entry), writes, deletes);
        }

        _folder.Commit(writes.Select(write => (write.Path, write.Text)).ToList(), deletes);

        foreach (var write in writes)
        {
            write.Entry.File = write.Path;
            write.Entry.Text = write.Text;
        }

        if (_nextCardIdChanged)
        {
            _folder.WriteManifest(_nextCardId);
            _nextCardIdChanged = false;
        }
    }

    private static void Collect(
        IEnumerable<BoardEntry> entries,
        HashSet<string> files,
        Func<BoardEntry, string> pathOf,
        Func<BoardEntry, string> render,
        List<(string Path, string Text, BoardEntry Entry)> writes,
        List<string> deletes)
    {
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var text = render(entry);

            // Untouched: the file stays as it is, under the name it has — a person may have chosen it.
            if (entry.File is not null && string.Equals(text, entry.Text, StringComparison.Ordinal))
            {
                kept.Add(entry.File);
                continue;
            }

            var path = pathOf(entry);
            kept.Add(path);
            writes.Add((path, text, entry));
        }

        // A file that was read and is not kept any more belongs to a card or a note that was removed.
        foreach (var file in files)
            if (!kept.Contains(file))
                deletes.Add(file);

        files.Clear();
        files.UnionWith(kept);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _fileLock.Dispose();
        _gate.Release();
    }
}
