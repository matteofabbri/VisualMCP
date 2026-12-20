using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Snitch.Storage.Schema;
using Snitch.Workspace;

namespace Snitch.Storage;

/// <summary>One stored context fact.</summary>
public sealed record ContextEntry(string Value, string? Stamp, DateTimeOffset UpdatedAt);

/// <summary>One write this server performed on a file, as recorded in the edit history.</summary>
public sealed record AppliedEditEntry(
    long Id, DateTimeOffset AppliedAt, string Tool, string? Rules, string File,
    string BeforeHash, string AfterHash, int BeforeChars, int AfterChars)
{
    /// <summary>False when the write left the text identical — a rewrite that reported but changed nothing.</summary>
    public bool ContentChanged => BeforeHash != AfterHash;

    /// <summary>Whether the pre-write text was kept, so the edit can be undone.</summary>
    public bool Revertible { get; init; }
}

/// <summary>A resolved NuGet package as the project actually uses it, one row per target framework.</summary>
public sealed record PackageFact(string Project, string Id, string Version, string Tfm, bool Direct);

/// <summary>One edge of the resolved package graph: who pulls what in, per target framework.</summary>
public sealed record PackageDependency(
    string Project, string ParentId, string ParentVersion, string Tfm, string ChildId, string ChildVersion);

/// <summary>
/// The project's on-disk context store, split per domain into three SQLite databases under
/// <c>&lt;solution directory&gt;/.visualMCP/</c>: <c>visualmcp.db</c> keeps the facts that are expensive to
/// recompute (today: the last inspection report) so they survive a restart of the server, while the
/// board and the indexes live in their own files — see <see cref="EnsureBoardDatabase"/> and
/// <see cref="EnsureMetacodeDatabase"/>.
/// </summary>
public interface IVisualMcpStore
{
    /// <summary>The main database path, or null until a solution is known.</summary>
    string? DatabasePath { get; }

    /// <summary>
    /// Why the store could not be opened or the last command-log row could not be written, with when;
    /// null while everything works. A failed write never fails a tool call, so this is where it shows.
    /// </summary>
    string? StoreProblem => null;

    /// <summary>
    /// Opens the main store if it is not open yet and returns the database path, or null when it is
    /// unavailable. Other owners of the same file (the kanban board) open their own connection.
    /// </summary>
    string? EnsureDatabase();

    /// <summary>
    /// Ensures the board's own database (<c>board.db</c>) beside the main one and returns its path, or
    /// null when the workspace has no store. First call copies the board tables an older build wrote
    /// into <c>visualmcp.db</c> and drops them there.
    /// </summary>
    string? EnsureBoardDatabase();

    /// <summary>
    /// Ensures the indexes' own database (<c>metacode.db</c>) beside the main one and returns its path,
    /// or null when the workspace has no store. Same first-call migration as the board.
    /// </summary>
    string? EnsureMetacodeDatabase();

    /// <summary>Stores a fact; <paramref name="stamp"/> is an opaque freshness token the caller compares.</summary>
    void Set(string key, string value, string? stamp = null);

    /// <summary>Reads a fact, or null when absent (or when the store is unavailable).</summary>
    ContextEntry? Get(string key);

    bool Remove(string key);

    /// <summary>
    /// Takes (or renews) a named cross-process lease for background work in this workspace. The
    /// database is shared by every server a client starts on the same workspace, and two of them
    /// rebuilding the same index is pure waste: the owner keeps the lease alive with its heartbeat,
    /// and a dead owner's lease is stolen once it is older than <paramref name="ttl"/>.
    /// </summary>
    bool TryAcquireBackgroundLease(string name, TimeSpan ttl);

    /// <summary>Drops a lease this process owns; another live process's lease is left alone.</summary>
    void ReleaseBackgroundLease(string name);

    /// <summary>
    /// Appends one received tool call (date, time, tool, arguments) to the command log. Silently does
    /// nothing when no database is available: logging must never fail a tool call.
    /// </summary>
    void RecordCommand(string tool, string? arguments = null);

    /// <summary>The most recent commands, newest first.</summary>
    IReadOnlyList<CommandLogEntry> RecentCommands(int limit, string? tool = null);

    /// <summary>How many commands are in the log.</summary>
    int CommandCount();

    /// <summary>
    /// Records one file write (who, which rules, before/after hashes). This is the solution's local
    /// history: it makes an applied rewrite auditable and revertible without keeping whole file copies.
    /// </summary>
    void RecordEdit(string tool, string file, string? rules, string beforeText, string afterText);

    /// <summary>The most recent edits, newest first, optionally for one file.</summary>
    IReadOnlyList<AppliedEditEntry> RecentEdits(int limit, string? file = null);

    /// <summary>How many edits are recorded.</summary>
    int EditCount();

    /// <summary>The recorded text of an edit before it happened, or null when it was not kept.</summary>
    string? EditBeforeText(long id);

    /// <summary>One edit by id, or null.</summary>
    AppliedEditEntry? Edit(long id);

    // ── package facts ────────────────────────────────────────────────────────
    /// <summary>Replaces a project's package facts (one row per package and target framework).</summary>
    void ReplacePackages(string project, IReadOnlyList<PackageFact> packages);

    /// <summary>Replaces a project's package dependency edges.</summary>
    void ReplacePackageDependencies(string project, IReadOnlyList<PackageDependency> dependencies);

    IReadOnlyList<PackageFact> Packages(string? project = null, int limit = 2000);

    /// <summary>The edges that pull a package in.</summary>
    IReadOnlyList<PackageDependency> PackageDependencies(string? project, string? childId = null, int limit = 500);

    int PackageCount();
}

/// <summary>
/// Lazily opens the workspace's store databases, keyed on the primary (shallowest) solution. The store
/// is split per domain into three files under <c>&lt;solution&gt;/.visualMCP/</c> — <c>visualmcp.db</c>
/// (this class: facts, command log, history, packages, artifacts, leases, text index), <c>board.db</c>
/// (the plan, through <see cref="EnsureBoardDatabase"/>) and <c>metacode.db</c> (the indexes, through
/// <see cref="EnsureMetacodeDatabase"/>) — so a writer in one domain never serializes on a writer in
/// another. Every operation degrades to a no-op when no solution is loaded or SQLite cannot be used:
/// the store is an optimisation, never a dependency.
/// </summary>
public sealed partial class VisualMcpStore : IVisualMcpStore, IDisposable
{
    private readonly IRoslynWorkspace _workspace;

    /// <summary>
    /// The one SQLite connection of a domain is the shared resource its gate protects, so the gates are
    /// semaphores rather than monitors: a monitor is reentrant, and the discipline the codebase works
    /// under is "collections get concurrent containers, resources get a semaphore" — with every
    /// connection call made before the gate is taken, never inside it.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _connection;
    private string? _storeDirectory;
    private bool _unavailable;
    private DateTimeOffset _retryAt;
    private string? _problem;

    /// <summary>How long an unavailable store waits before it tries to open the database again.</summary>
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    public string? StoreProblem => _problem;

    /// <summary>The board domain's tables, which move from <c>visualmcp.db</c> into <c>board.db</c>.</summary>
    private static readonly string[] BoardDomainTables =
        ["board_item", "board_comment", "board_history", "board_memory"];

    /// <summary>The indexes domain's tables, which move from <c>visualmcp.db</c> into <c>metacode.db</c>.</summary>
    private static readonly string[] MetacodeDomainTables =
    [
        "mc_document", "mc_tree", "mc_node", "source_document",
        "si_symbol", "si_usage", "si_document", "si_metacode",
    ];

    /// <summary>Takes the main gate; dispose the returned scope to release it (all paths, returns included).</summary>
    private GateScope Gate()
    {
        _gate.Wait();
        return new GateScope(_gate);
    }

    private readonly struct GateScope(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    public VisualMcpStore(IRoslynWorkspace workspace) => _workspace = workspace;

    public string? DatabasePath { get; private set; }

    public string? EnsureDatabase()
    {
        Connection();
        return DatabasePath;
    }

    /// <summary>
    /// Ensures the board's own database (<c>board.db</c>) exists beside the main one and returns its
    /// path, or null when the workspace has no store. On the first call the board tables an older
    /// build wrote into <c>visualmcp.db</c> are copied over (verified, then dropped there); a database
    /// that already exists is left exactly as it is.
    /// </summary>
    public string? EnsureBoardDatabase()
    {
        try
        {
            if (EnsureDatabase() is null) return null;
            var path = Path.Combine(Path.GetDirectoryName(DatabasePath)!, "board.db");
            VisualMcpStoreDomain.Prepare(path, DatabasePath!, BoardDomainTables, VisualMcpSchema.EnsureBoard);
            using (Gate()) VisualMcpStoreDomain.DropLegacyTables(_connection!, BoardDomainTables);
            return path;
        }
        catch (Exception cause) when (cause is SqliteException or IOException or InvalidOperationException)
        {
            // The store is an optimisation: a domain database that cannot be prepared right now
            // degrades to no-board, and the next call retries the preparation from scratch.
            _ = cause;
            return null;
        }
    }

    /// <summary>
    /// Ensures the indexes' own database (<c>metacode.db</c>) exists beside the main one and returns
    /// its path, or null when the workspace has no store. Same first-call migration as the board.
    /// </summary>
    public string? EnsureMetacodeDatabase()
    {
        try
        {
            if (EnsureDatabase() is null) return null;
            var path = Path.Combine(Path.GetDirectoryName(DatabasePath)!, "metacode.db");
            VisualMcpStoreDomain.Prepare(path, DatabasePath!, MetacodeDomainTables, VisualMcpSchema.EnsureMetacode);
            using (Gate()) VisualMcpStoreDomain.DropLegacyTables(_connection!, MetacodeDomainTables);
            return path;
        }
        catch (Exception cause) when (cause is SqliteException or IOException or InvalidOperationException)
        {
            _ = cause;
            return null;
        }
    }

    public void Set(string key, string value, string? stamp = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var connection = Connection();
        if (connection is null) return;

        try
        {
            using var context = VisualMcpSchema.CreateContext(connection);
            var fact = context.ContextFacts.FirstOrDefault(row => row.Key == key);
            if (fact is null)
                context.ContextFacts.Add(new ContextFactRow
                {
                    Key = key,
                    Value = value,
                    Stamp = stamp,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });
            else
            {
                fact.Value = value;
                fact.Stamp = stamp;
                fact.UpdatedAt = DateTimeOffset.UtcNow;
            }

            context.SaveChanges();
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            // Degrade silently: a cache write failing must never fail the tool call.
        }
    }

    public ContextEntry? Get(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var connection = Connection();
        if (connection is null) return null;

        try
        {
            using var context = VisualMcpSchema.CreateContext(connection);
            var fact = context.ContextFacts
                .AsNoTracking()
                .Where(row => row.Key == key)
                .Select(row => new { row.Value, row.Stamp, row.UpdatedAt })
                .FirstOrDefault();

            return fact is null ? null : new ContextEntry(fact.Value, fact.Stamp, fact.UpdatedAt);
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    public bool Remove(string key)
    {
        var connection = Connection();
        if (connection is null) return false;

        try
        {
            using var context = VisualMcpSchema.CreateContext(connection);
            return context.ContextFacts.Where(row => row.Key == key).ExecuteDelete() > 0;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    // ── command log ──────────────────────────────────────────────────────────
    public void RecordCommand(string tool, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(tool)) return;
        var connection = Connection();
        if (connection is null) return;

        var now = DateTimeOffset.UtcNow;
        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                context.CommandLog.Add(new CommandLogRow
                {
                    OccurredAt = now,
                    Date = now.ToString("yyyy-MM-dd"),
                    Time = now.ToString("HH:mm:ss"),
                    Tool = tool,
                    Arguments = arguments,
                });
                context.SaveChanges();
            }
        }
        catch (Exception ex)
        {
            // A log write must never fail the tool call it describes — but it must not vanish either.
            _problem = $"{now:O} the command log row for '{tool}' was not written ({ex.GetType().Name}: {ex.GetBaseException().Message}).";
        }
    }

    public IReadOnlyList<CommandLogEntry> RecentCommands(int limit, string? tool = null)
    {
        if (limit < 1) limit = 1;
        if (limit > 5000) limit = 5000;

        var connection = Connection();
        if (connection is null) return [];

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                var query = context.CommandLog.AsNoTracking().AsQueryable();
                if (tool is not null) query = query.Where(entry => entry.Tool == tool);

                return query
                    .OrderByDescending(entry => entry.Id)
                    .Take(limit)
                    .Select(entry => new { entry.Id, entry.OccurredAt, entry.Tool, entry.Arguments })
                    .ToList()
                    .Select(entry => new CommandLogEntry(entry.Id, entry.OccurredAt, entry.Tool, entry.Arguments))
                    .ToList();
            }
        }
        catch (SqliteException)
        {
            return [];
        }
    }

    public int CommandCount()
    {
        var connection = Connection();
        if (connection is null) return 0;

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                return context.CommandLog.Count();
            }
        }
        catch (SqliteException)
        {
            return 0;
        }
    }

    // ── edit history ─────────────────────────────────────────────────────────
    public void RecordEdit(string tool, string file, string? rules, string beforeText, string afterText)
    {
        if (string.IsNullOrWhiteSpace(tool) || string.IsNullOrWhiteSpace(file)) return;
        var connection = Connection();
        if (connection is null) return;

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                context.AppliedEdits.Add(new AppliedEditRow
                {
                    AppliedAt = DateTimeOffset.UtcNow,
                    Tool = tool,
                    Rules = rules,
                    File = file,
                    BeforeHash = ContentHash(beforeText),
                    AfterHash = ContentHash(afterText),
                    BeforeChars = beforeText.Length,
                    AfterChars = afterText.Length,
                    BeforeText = Compress(beforeText),
                });
                context.SaveChanges();
            }
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            // History is a convenience: losing a row must never fail the write it describes.
        }
    }

    public IReadOnlyList<AppliedEditEntry> RecentEdits(int limit, string? file = null)
    {
        if (limit < 1) limit = 1;
        if (limit > 5000) limit = 5000;

        var connection = Connection();
        if (connection is null) return [];

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                var query = context.AppliedEdits.AsNoTracking().AsQueryable();
                if (file is not null) query = query.Where(edit => edit.File == file);

                return query
                    .OrderByDescending(edit => edit.Id)
                    .Take(limit)
                    .Select(edit => new
                    {
                        edit.Id,
                        edit.AppliedAt,
                        edit.Tool,
                        edit.Rules,
                        edit.File,
                        edit.BeforeHash,
                        edit.AfterHash,
                        edit.BeforeChars,
                        edit.AfterChars,
                        Revertible = edit.BeforeText != null,
                    })
                    .ToList()
                    .Select(edit => new AppliedEditEntry(
                        edit.Id, edit.AppliedAt, edit.Tool, edit.Rules, edit.File,
                        edit.BeforeHash, edit.AfterHash, edit.BeforeChars, edit.AfterChars)
                    {
                        Revertible = edit.Revertible,
                    })
                    .ToList();
            }
        }
        catch (SqliteException)
        {
            return [];
        }
    }

    public int EditCount()
    {
        var connection = Connection();
        if (connection is null) return 0;

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                return context.AppliedEdits.Count();
            }
        }
        catch (SqliteException)
        {
            return 0;
        }
    }

    /// <summary>
    /// A short content hash: enough to tell "the file changed" from "the rewrite reported itself but
    /// left the text identical", without keeping a copy of the text.
    /// </summary>
    public static string ContentHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    public AppliedEditEntry? Edit(long id)
    {
        var connection = Connection();
        if (connection is null) return null;

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                var edit = context.AppliedEdits
                    .AsNoTracking()
                    .Where(row => row.Id == id)
                    .Select(row => new
                    {
                        row.Id,
                        row.AppliedAt,
                        row.Tool,
                        row.Rules,
                        row.File,
                        row.BeforeHash,
                        row.AfterHash,
                        row.BeforeChars,
                        row.AfterChars,
                        Revertible = row.BeforeText != null,
                    })
                    .FirstOrDefault();

                return edit is null
                    ? null
                    : new AppliedEditEntry(edit.Id, edit.AppliedAt, edit.Tool, edit.Rules, edit.File,
                        edit.BeforeHash, edit.AfterHash, edit.BeforeChars, edit.AfterChars)
                    {
                        Revertible = edit.Revertible,
                    };
            }
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    public string? EditBeforeText(long id)
    {
        var connection = Connection();
        if (connection is null) return null;

        try
        {
            using (Gate())
            {
                using var context = VisualMcpSchema.CreateContext(connection);
                var text = context.AppliedEdits
                    .AsNoTracking()
                    .Where(row => row.Id == id)
                    .Select(row => row.BeforeText)
                    .FirstOrDefault();

                return text is null ? null : Decompress(text);
            }
        }
        catch (Exception ex) when (ex is SqliteException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The compressed whole-file text the local-history store shares with the edit history.</summary>
    internal static byte[] CompressText(string text) => Compress(text);

    /// <summary>The inverse of <see cref="CompressText"/>.</summary>
    internal static string DecompressText(byte[] bytes) => Decompress(bytes);

    /// <summary>
    /// The pre-write text is kept compressed so an edit can actually be undone: a hash alone proves
    /// that something changed, it cannot restore it.
    /// </summary>
    private static byte[] Compress(string text)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            gzip.Write(bytes, 0, bytes.Length);
        }

        return buffer.ToArray();
    }

    private static string Decompress(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>Adds a column to an existing table when it is missing; the schema itself is create-only.</summary>
    private static void EnsureColumn(SqliteConnection connection, string table, string column, string type)
    {
        try
        {
            using var inspect = connection.CreateCommand();
            inspect.CommandText = $"PRAGMA table_info({table});";
            var present = false;
            using (var reader = inspect.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    {
                        present = true;
                        break;
                    }
                }
            }

            if (present) return;

            using var alter = connection.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {type};";
            alter.ExecuteNonQuery();
        }
        catch (SqliteException)
        {
            // An older database that cannot be migrated simply keeps working without the column.
        }
    }

    private SqliteConnection? Connection()
    {
        using (Gate())
        {
            // Unavailable is not for ever: a lock held by another process at startup goes away.
            if (_unavailable && DateTimeOffset.UtcNow < _retryAt) return null;
            if (_connection is not null) return _connection;

            // Resolved once and never again: the store belongs to the workspace, not to whichever
            // solution happens to be active. Keying it on LoadedSolutionPath is what forked a second
            // database (and a second board) when a nested .sln was activated.
            var storeDirectory = _storeDirectory ??= ResolveStoreDirectory();
            if (string.IsNullOrWhiteSpace(storeDirectory)) return null;

            try
            {
                var visualMcpDirectory = Path.Combine(storeDirectory, ".visualMCP");
                Directory.CreateDirectory(visualMcpDirectory);
                var databasePath = Path.Combine(visualMcpDirectory, "visualmcp.db");

                var connection = new SqliteConnection($"Data Source={databasePath}");
                connection.Open();

                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "PRAGMA busy_timeout=5000;";
                    command.ExecuteNonQuery();
                    // WAL lets readers run beside a writer and survives the crash of either; the mode
                    // is persistent per file, so setting it on every open is idempotent.
                    // Switching to WAL needs the file to itself; with another process holding it, the
                    // switch fails — which must not take the whole store down. Stay in the current mode.
                    try
                    {
                        command.CommandText = "PRAGMA journal_mode=WAL;";
                        command.ExecuteNonQuery();
                    }
                    catch (SqliteException) { }
                }

                VisualMcpSchema.Ensure(connection);

                // A database created before the history kept file contents gains the column in place.
                EnsureColumn(connection, "applied_edit", "before_text", "BLOB");

                _connection = connection;
                DatabasePath = databasePath;
                _unavailable = false;
                _problem = null;
                return connection;
            }
            catch (Exception ex)
            {
                // No SQLite, no write permission, read-only folder, a lock: run without the store for
                // now, say why, and try again after RetryAfter.
                _unavailable = true;
                _retryAt = DateTimeOffset.UtcNow + RetryAfter;
                _problem = $"{DateTimeOffset.UtcNow:O} the database could not be opened ({ex.GetType().Name}: {ex.Message}); retrying in {RetryAfter.TotalSeconds:0}s.";
                return null;
            }
        }
    }

    /// <summary>
    /// Directory the workspace's database lives in: the directory of its primary solution, which is
    /// the shallowest <c>.sln</c>/<c>.slnx</c> discovery finds under the pinned root — the same one
    /// the environment picks as its default active solution. Null when the workspace has no solution.
    /// </summary>
    private string? ResolveStoreDirectory()
    {
        var solutionPath = _workspace.DiscoverSolutionPath();
        return string.IsNullOrWhiteSpace(solutionPath) ? null : Path.GetDirectoryName(solutionPath);
    }

    public void Dispose()
    {
        using (Gate())
        {
            _connection?.Dispose();
            _connection = null;
        }
    }
}
