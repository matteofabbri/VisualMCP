using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Snitch.Storage;

namespace Snitch.Planning;

/// <summary>
/// The board in one small block: what an agent needs to see attached to another answer. Null is the
/// answer of an empty board — there is nothing to point at yet, and attaching "0 cards" to every
/// documentation read would teach the reader to ignore it.
/// </summary>
public sealed record BoardSummary(
    IReadOnlyDictionary<string, int> Totals,
    int OpenCount,
    int ItemCount,
    BoardSummaryNext? Next,
    string Hint,
    int MemoryCount = 0,
    IReadOnlyList<string>? MemoryPinned = null);

/// <summary>The outcome of one <c>board_remember</c>: what it wrote and what it replaced.</summary>
public sealed record BoardMemoryResult(
    bool Remembered,
    bool Unchanged,
    int? Id,
    string Topic,
    string? Kind,
    bool Replaced,
    int? PreviousId,
    string? Error = null)
{
    public static BoardMemoryResult Fail(string topic, string error) =>
        new(false, false, null, topic, null, false, null, error);
}

/// <summary>The card a session should pick up, in the brief's own order.</summary>
public sealed record BoardSummaryNext(int Id, string Title, string Status, string Priority, int IdleDays);

/// <summary>
/// A Jira-style board kept as text files in the solution's board folder
/// (<c>&lt;solution directory&gt;/.visualMCP/board/</c>): one Markdown file per card, one per durable
/// note. Items move across the five columns, carry priority, labels and an assignee, take comments,
/// and record every field change in the card's own file so the state of an item is never a guess.
/// </summary>
public interface IBoardService
{
    Task<BoardAddResult> AddAsync(string title, string? description, string? status, string? priority,
        string[]? labels, string? assignee, string[]? steps = null);

    Task<BoardUpdateResult> UpdateAsync(int id, string? title, string? description, string? priority,
        string[]? labels, string? assignee);

    Task<BoardMoveResult> MoveAsync(int id, string status, int? position, string? note = null, string? author = null);

    /// <summary>
    /// Move several cards to one column in a single pass: one save, one renumbering of the destination
    /// column, and the same note recorded on each card. An id that does not exist is reported in
    /// <c>missing</c> and the rest still move — a batch never fails halfway.
    /// </summary>
    Task<BoardMoveManyResult> MoveManyAsync(IReadOnlyList<int> ids, string status, string? note = null, string? author = null);

    Task<BoardCommentResult> CommentAsync(int id, string body, string? author);
    Task<BoardDeleteResult> DeleteAsync(int id);
    Task<BoardShowResult> ShowAsync(int id);
    Task<BoardListResult> ListAsync(string? status, string? label, string? assignee, string? priority, string? text);
    Task<BoardBoardResult> BoardAsync();

    /// <summary>
    /// The one call that answers "what is missing / what comes next": counts, the card to pick up, every
    /// open card with its age and a stale flag, and the cards that need a look. Compact on purpose.
    /// </summary>
    Task<BoardBriefResult> BriefAsync(int staleDays);

    /// <summary>Counts plus the next card — small enough to attach to another answer (null when the board is empty).</summary>
    Task<BoardSummary?> SummaryAsync();

    /// <summary>
    /// Cross-checks every open card against THIS build: the tool names a card names are matched against
    /// <paramref name="knownTools"/> and the file paths it names are checked under the solution root.
    /// <paramref name="close"/> moves the cards whose named tools all exist to done, with the evidence
    /// recorded as a comment — a candidate is never closed silently.
    /// </summary>
    Task<BoardAuditResult> AuditAsync(IReadOnlyCollection<string> knownTools, bool close, string? author);

    /// <summary>
    /// Create many cards in one pass, keyed on the title so a re-run is a no-op — or an update,
    /// when <paramref name="existing"/> is "update". This is the bridge between a written backlog
    /// (a gap inventory, a plan) and the board: the document stays the source of truth and the board
    /// mirrors it without duplicates.
    /// </summary>
    Task<BoardImportResult> ImportAsync(IReadOnlyList<CardDraft> cards, string? existing);

    /// <summary>The board as Markdown, one section per column — for a document, a PR or a plan.</summary>
    Task<BoardExportResult> ExportAsync(string? status);

    /// <summary>
    /// Write a durable note — a fact, a decision, a constraint — under a topic. One current version per
    /// topic: a new body supersedes the previous one instead of duplicating it, and an identical body is
    /// a no-op (which is what makes the import idempotent).
    /// </summary>
    Task<BoardMemoryResult> RememberAsync(string topic, string body, string? kind, string[]? labels,
        bool pinned, string? source);

    /// <summary>Find the current memories: exact <paramref name="topic"/>, or a search over topic and body.</summary>
    Task<BoardRecallResult> RecallAsync(string? topic, string? query, string? kind, string? label, bool pinnedOnly, int limit);

    /// <summary>Retire a topic: its versions stay as history in its file, nothing is current any more.</summary>
    Task<BoardForgetResult> ForgetAsync(string topic);

    /// <summary>Tick the checklist a card's description holds (1-based steps), the one create_task_checklist writes.</summary>
    Task<BoardTickResult> TickPlanAsync(int id, int[]? done, int[]? notDone);
}

public sealed class BoardService : IBoardService
{
    /// <summary>The columns, left to right. This order is the board's contract.</summary>
    public static readonly string[] Statuses = ["backlog", "todo", "in_progress", "review", "done"];

    private static readonly string[] Priorities = ["lowest", "low", "medium", "high", "highest"];

    /// <summary>Tool-shaped identifiers: lowercase snake_case, which is the shape this server's names have.</summary>
    private static readonly Regex SnakeCase = new(
        @"(?<![A-Za-z0-9_])([a-z][a-z0-9]*(?:_[a-z0-9]+)+)(?![A-Za-z0-9_])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>A path with at least one folder segment and an extension (docs/gaps.md, SNITCH/Planning/BoardService.cs).</summary>
    private static readonly Regex FilePath = new(
        @"(?<![A-Za-z0-9_])((?:[A-Za-z0-9_.\-]+[\\/])+[A-Za-z0-9_.\-]+\.[A-Za-z0-9]{1,6})(?![A-Za-z0-9_])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Board vocabulary that has the shape of a tool name but is not one.</summary>
    private static readonly HashSet<string> NotAName = new(StringComparer.OrdinalIgnoreCase)
    {
        "in_progress", "dry_run", "done", "todo", "backlog", "review",
    };

    /// <summary>
    /// Extensions worth checking on disk. A card quotes table names, PRAGMA flags and temp file names in
    /// the same backticks as paths; only a file that a reader could open is reported missing.
    /// </summary>
    private static readonly HashSet<string> CheckableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".csproj", ".sln", ".slnx", ".md", ".json", ".ps1", ".sh", ".py", ".yml", ".yaml",
        ".xaml", ".axaml", ".cshtml", ".razor", ".vb", ".fs", ".sql", ".props", ".targets", ".pubxml",
        ".http", ".rest", ".xml", ".config",
    };

    /// <summary>The refusal every board operation returns when the workspace has no store.</summary>
    private const string NoStoreError =
        "No solution is loaded (or its folder is not writable), so there is no board folder. " +
        "If check_solution shows a workspace root that is not a project, call load_solution with the .sln/.slnx path. " +
        "Start the server in a folder that contains a .sln/.slnx (or pass --root), so the workspace has a store.";

    private readonly IVisualMcpStore _store;

    public BoardService(IVisualMcpStore store) => _store = store;

    // ── items ────────────────────────────────────────────────────────────────
    public Task<BoardAddResult> AddAsync(string title, string? description, string? status, string? priority,
        string[]? labels, string? assignee, string[]? steps = null)
    {
        if (string.IsNullOrWhiteSpace(title)) return Fail<BoardAddResult>("A title is required.");

        var column = NormalizeStatus(status);
        if (column is null) return Fail<BoardAddResult>(StatusError(status));

        var level = NormalizePriority(priority);
        if (level is null) return Fail<BoardAddResult>(PriorityError(priority));

        return With<BoardAddResult>(session =>
        {
            var now = DateTimeOffset.UtcNow;
            var item = new CardEntry
            {
                Id = session.NextCardId++,
                Title = title.Trim(),
                Description = ComposeDescription(description, steps),
                Status = column!,
                Priority = level!,
                Labels = Split(Join(labels)),
                Assignee = assignee,
                Position = NextPosition(session, column!),
                CreatedAt = now,
                UpdatedAt = now,
            };

            session.Cards.Add(item);
            Record(item, "created", null, column, now);
            session.SaveChanges();

            return new BoardAddResult
            {
                Added = true,
                Id = item.Id,
                Status = column,
                Priority = level,
                Position = item.Position,
                StepCount = steps?.Length ?? 0,
                Item = Shape(item, 0),
            };
        });
    }

    public Task<BoardUpdateResult> UpdateAsync(int id, string? title, string? description, string? priority,
        string[]? labels, string? assignee)
    {
        if (id < 1) return Fail<BoardUpdateResult>("A valid item id is required.");

        var level = priority is null ? null : NormalizePriority(priority);
        if (priority is not null && level is null) return Fail<BoardUpdateResult>(PriorityError(priority));

        return With<BoardUpdateResult>(session =>
        {
            var item = Find(session, id);
            if (item is null) return new BoardUpdateResult { Error = $"No board item with id {id}." };

            var now = DateTimeOffset.UtcNow;
            var changes = new List<BoardChange>();

            void Apply(string field, string? value)
            {
                if (value is null) return;
                var (old, set) = FieldAccess(item, field);
                if (string.Equals(old, value, StringComparison.Ordinal)) return;

                set(value);
                item.UpdatedAt = now;
                Record(item, field, old, value, now);
                changes.Add(new BoardChange(field, old, value));
            }

            Apply("title", title?.Trim());
            Apply("description", description);
            Apply("priority", level);
            // An empty array clears the set; null (the argument omitted) leaves it alone.
            Apply("labels", labels is null ? null : Join(labels) ?? string.Empty);
            Apply("assignee", assignee);

            if (changes.Count == 0)
            {
                return new BoardUpdateResult
                {
                    Updated = false,
                    Id = id,
                    Note = "Nothing to change: the values already match.",
                };
            }

            session.SaveChanges();
            return new BoardUpdateResult { Updated = true, Id = id, Changes = changes, Item = Shape(item, item.Comments.Count) };
        });
    }

    public Task<BoardMoveResult> MoveAsync(int id, string status, int? position, string? note = null, string? author = null)
    {
        if (id < 1) return Fail<BoardMoveResult>("A valid item id is required.");

        var column = NormalizeStatus(status);
        if (column is null) return Fail<BoardMoveResult>(StatusError(status));

        return With<BoardMoveResult>(session =>
        {
            var item = Find(session, id);
            if (item is null) return new BoardMoveResult { Error = $"No board item with id {id}." };

            var now = DateTimeOffset.UtcNow;
            var from = item.Status;
            var target = position ?? NextPosition(session, column!);
            var statusChanged = !string.Equals(from, column, StringComparison.Ordinal);

            item.Status = column!;
            item.Position = target;
            item.UpdatedAt = now;

            if (statusChanged)
                Record(item, "status", from, column, now);
            Record(item, "position", null, target.ToString(), now);

            // The definition of done is recorded, not implied: closing a card carries its evidence.
            if (!string.IsNullOrWhiteSpace(note))
                Comment(item, author ?? "agent", $"moved to {column}: {note.Trim()}", now);

            Renumber(session, column!);
            if (statusChanged)
                Renumber(session, from);

            session.SaveChanges();

            return new BoardMoveResult
            {
                Moved = true,
                Id = id,
                From = from,
                To = column,
                Position = target,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                Item = Shape(item, item.Comments.Count),
            };
        });
    }

    public Task<BoardMoveManyResult> MoveManyAsync(IReadOnlyList<int> ids, string status, string? note = null, string? author = null)
    {
        // The caller's order is the order the cards land in, so the batch reads as "these, in this order".
        var wanted = ids.Where(id => id > 0).Distinct().ToList();
        if (wanted.Count == 0) return Fail<BoardMoveManyResult>("At least one card id is required.");

        var column = NormalizeStatus(status);
        if (column is null) return Fail<BoardMoveManyResult>(StatusError(status));

        return With<BoardMoveManyResult>(session =>
        {
            var byId = session.Cards
                .Where(card => wanted.Contains(card.Id))
                .ToDictionary(card => card.Id);

            var missing = wanted.Where(id => !byId.ContainsKey(id)).ToList();
            if (byId.Count == 0)
            {
                return new BoardMoveManyResult
                {
                    Error = $"No board item with the id(s) {string.Join(", ", missing)}.",
                    Missing = missing,
                };
            }

            var now = DateTimeOffset.UtcNow;
            var next = NextPosition(session, column!);
            var moved = new List<(int Id, string From, int Position)>();
            var left = new HashSet<string>(StringComparer.Ordinal);

            foreach (var id in wanted)
            {
                if (!byId.TryGetValue(id, out var item)) continue;

                var from = item.Status;
                var target = next++;
                var statusChanged = !string.Equals(from, column, StringComparison.Ordinal);

                item.Status = column!;
                item.Position = target;
                item.UpdatedAt = now;

                if (statusChanged)
                {
                    Record(item, "status", from, column, now);
                    left.Add(from);
                }
                Record(item, "position", null, target.ToString(), now);

                // The evidence is written once per card: the note describes the batch, the comment sits on each.
                if (!string.IsNullOrWhiteSpace(note))
                    Comment(item, author ?? "agent", $"moved to {column}: {note.Trim()}", now);

                moved.Add((id, from, target));
            }

            Renumber(session, column!);
            foreach (var from in left) Renumber(session, from);

            session.SaveChanges();

            return new BoardMoveManyResult
            {
                Moved = moved.Count,
                To = column,
                Ids = moved.Select(entry => entry.Id).ToList(),
                Missing = missing.Count > 0 ? missing : null,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                Cards = moved.Select(entry => new BoardMovedCard(entry.Id, entry.From, entry.Position)).ToList(),
            };
        });
    }

    public Task<BoardCommentResult> CommentAsync(int id, string body, string? author)
    {
        if (id < 1) return Fail<BoardCommentResult>("A valid item id is required.");
        if (string.IsNullOrWhiteSpace(body)) return Fail<BoardCommentResult>("The comment body is required.");

        return With<BoardCommentResult>(session =>
        {
            var item = Find(session, id);
            if (item is null) return new BoardCommentResult { Error = $"No board item with id {id}." };

            var now = DateTimeOffset.UtcNow;
            var comment = Comment(item, author, body.Trim(), now);
            item.UpdatedAt = now;
            session.SaveChanges();

            return new BoardCommentResult
            {
                Commented = true,
                Item = id,
                Comment = new BoardComment(comment.Id, author, body.Trim(), now.ToString("O")),
                CommentCount = item.Comments.Count,
            };
        });
    }

    public Task<BoardDeleteResult> DeleteAsync(int id)
    {
        if (id < 1) return Fail<BoardDeleteResult>("A valid item id is required.");

        return With<BoardDeleteResult>(session =>
        {
            var item = Find(session, id);
            if (item is null) return new BoardDeleteResult { Error = $"No board item with id {id}." };

            // What the caller is shown is what was there the moment before the file went away.
            var removed = Shape(item, item.Comments.Count);
            session.Cards.Remove(item);
            session.SaveChanges();

            return new BoardDeleteResult { Deleted = true, Id = id, Item = removed };
        });
    }

    public Task<BoardShowResult> ShowAsync(int id)
    {
        if (id < 1) return Fail<BoardShowResult>("A valid item id is required.");

        return With<BoardShowResult>(session =>
        {
            var item = Find(session, id);
            if (item is null) return new BoardShowResult { Error = $"No board item with id {id}." };

            return new BoardShowResult
            {
                Item = Shape(item, item.Comments.Count),
                Comments = item.Comments
                    .Select(comment => new BoardComment(comment.Id, comment.Author, comment.Body, comment.At.ToUniversalTime().ToString("O")))
                    .ToList(),
                History = item.History
                    .Select(entry => new BoardHistoryEntry(entry.Field, entry.From, entry.To, entry.At.ToUniversalTime().ToString("O")))
                    .ToList(),
            };
        });
    }

    public Task<BoardListResult> ListAsync(string? status, string? label, string? assignee, string? priority, string? text)
    {
        string? column = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            column = NormalizeStatus(status);
            if (column is null) return Fail<BoardListResult>(StatusError(status));
        }

        string? level = null;
        if (!string.IsNullOrWhiteSpace(priority))
        {
            level = NormalizePriority(priority);
            if (level is null) return Fail<BoardListResult>(PriorityError(priority));
        }

        return With<BoardListResult>(session =>
        {
            IEnumerable<CardEntry> query = session.Cards;

            if (column is not null) query = query.Where(item => item.Status == column);
            if (level is not null) query = query.Where(item => item.Priority == level);
            if (!string.IsNullOrWhiteSpace(assignee)) query = query.Where(item => item.Assignee == assignee);

            if (!string.IsNullOrWhiteSpace(label))
            {
                var wanted = label.Trim();
                query = query.Where(item => item.Labels.Contains(wanted, StringComparer.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                var needle = text.Trim();
                query = query.Where(item =>
                    Contains(item.Title, needle) || (item.Description is not null && Contains(item.Description, needle)));
            }

            var items = query
                .OrderBy(item => Array.IndexOf(Statuses, item.Status))
                .ThenBy(item => item.Position)
                .ThenBy(item => item.Id)
                .Select(item => Shape(item, item.Comments.Count))
                .ToList();

            return new BoardListResult
            {
                Count = items.Count,
                Filters = new BoardFilters(column, level, assignee, label, text),
                Items = items,
            };
        });
    }

    public Task<BoardBoardResult> BoardAsync() => With<BoardBoardResult>(session =>
    {
        var columns = Statuses.Select(status =>
        {
            var items = Items(session, status);
            return new BoardColumn(status, items.Count, items);
        }).ToList();

        var totals = columns.ToDictionary(column => column.Status, column => column.Count);

        return new BoardBoardResult
        {
            Columns = columns,
            Totals = totals,
            ItemCount = totals.Values.Sum(),
            DoneShare = totals.Values.Sum() == 0 ? null : Math.Round(100.0 * totals["done"] / totals.Values.Sum(), 1),
            Note = "Columns left to right: " + string.Join(" → ", Statuses) + ".",
        };
    });

    public Task<BoardBriefResult> BriefAsync(int staleDays) => With<BoardBriefResult>(session =>
    {
        var now = DateTimeOffset.UtcNow;
        var window = staleDays < 1 ? 14 : staleDays;

        var all = session.Cards;
        var comments = all.ToDictionary(item => item.Id, item => item.Comments.Count);
        var totals = Statuses.ToDictionary(status => status, status => all.Count(item => item.Status == status));
        var open = all.Where(item => item.Status != "done").ToList();

        // The card to pick up: work already started first, then what is waiting for a verdict, then the
        // queue — and inside a column the highest priority, then the board's own order.
        var ordered = open
            .OrderBy(item => StatusRank(item.Status))
            .ThenBy(item => PriorityRank(item.Priority))
            .ThenBy(item => item.Position)
            .ThenBy(item => item.Id)
            .ToList();

        var next = ordered.Count == 0 ? null : One(ordered[0], comments, now, window);
        var nextId = ordered.Count == 0 ? (int?)null : ordered[0].Id;

        var attention = open
            .Select(item => new { item, idle = Days(item.UpdatedAt, now), comments = comments.GetValueOrDefault(item.Id) })
            .Where(row => row.idle > window || (row.item.Status == "review" && row.idle > Math.Max(3, window / 2)))
            .OrderByDescending(row => row.idle)
            .Select(row => new BoardAttention(
                row.item.Id,
                row.item.Title,
                row.item.Status,
                row.idle,
                row.comments,
                row.item.Status == "review"
                    ? $"in review for {row.idle} days: verify it and close it, or send it back"
                    : $"untouched for {row.idle} days: still real, or already shipped? board_audit says which"))
            .ToList();

        // Durable notes ride along: the pinned ones in full enough to be useful, the rest by count.
        var memories = session.Notes.Where(note => !note.Forgotten).ToList();
        BoardMemoryBlock? memory = memories.Count == 0
            ? null
            : new BoardMemoryBlock(
                memories.Count,
                memories.Count(entry => entry.Pinned),
                memories
                    .OrderByDescending(entry => entry.Pinned)
                    .ThenByDescending(entry => entry.UpdatedAt)
                    .Take(5)
                    .Select(entry => new BoardMemoryRecent(entry.Topic, entry.Kind, entry.Pinned, Clip(entry.Body, 240)))
                    .ToList(),
                "board_recall{query} reads the rest; board_remember{topic, body, kind} writes one.");

        return new BoardBriefResult
        {
            Source = "The board is the source of truth for what is missing and what comes next. " +
                     "Memory notes, docs/gaps.md and any backlog file are historical records: do not read them to answer this.",
            Totals = totals,
            OpenCount = open.Count,
            ItemCount = all.Count,
            DoneShare = all.Count == 0 ? null : Math.Round(100.0 * totals["done"] / all.Count, 1),
            Next = next,
            Open = ordered.Select(item => One(item, comments, now, window)).ToList(),
            Attention = attention,
            Memory = memory,
            StaleAfterDays = window,
            NextCall = nextId is null
                ? "Nothing is open. Add a card with board_add, or ask the user what to do next."
                : $"board_show{{{nextId}}} for the card itself; board_audit to see which open cards this build already ships.",
        };
    });

    public Task<BoardSummary?> SummaryAsync() => TryRead(session =>
    {
        var now = DateTimeOffset.UtcNow;
        var all = session.Cards;
        var memories = session.Notes.Where(note => !note.Forgotten).ToList();

        // A board that holds only notes is still a board: the pinned ones must reach the docs read.
        if (all.Count == 0 && memories.Count == 0) return null;

        var open = all.Where(item => item.Status != "done").ToList();
        var next = open
            .OrderBy(item => StatusRank(item.Status))
            .ThenBy(item => PriorityRank(item.Priority))
            .ThenBy(item => item.Position)
            .ThenBy(item => item.Id)
            .FirstOrDefault();

        var hint = open.Count == 0
            ? memories.Count == 0
                ? "Nothing is open on the board."
                : "Nothing is open on the board; the pinned memory is attached."
            : "board_brief is the full answer to what is missing / what comes next. The board is the source of truth " +
              "for the plan — not these documents and not memory notes.";

        return new BoardSummary(
            Statuses.ToDictionary(status => status, status => all.Count(item => item.Status == status)),
            open.Count,
            all.Count,
            next is null ? null : new BoardSummaryNext(next.Id, next.Title, next.Status, next.Priority, Days(next.UpdatedAt, now)),
            hint,
            memories.Count,
            memories
                .Where(memory => memory.Pinned)
                .OrderByDescending(memory => memory.UpdatedAt)
                .Select(memory => memory.Topic)
                .Take(5)
                .ToList());
    });

    public Task<BoardAuditResult> AuditAsync(IReadOnlyCollection<string> knownTools, bool close, string? author) =>
        With<BoardAuditResult>(session =>
    {
        var now = DateTimeOffset.UtcNow;
        var root = SolutionRoot();
        var known = new HashSet<string>(knownTools ?? [], StringComparer.OrdinalIgnoreCase);

        var open = session.Cards
            .Where(item => item.Status != "done")
            .OrderBy(item => StatusRank(item.Status))
            .ThenBy(item => item.Position)
            .ThenBy(item => item.Id)
            .ToList();

        var checkedCards = new List<BoardAuditCard>();
        var candidates = new List<CardEntry>();
        var evidenceById = new Dictionary<int, string>();

        foreach (var item in open)
        {
            var text = string.Join('\n', new[] { item.Title, item.Description ?? string.Empty }
                .Concat(item.Comments.Select(comment => comment.Body)));

            var names = SnakeCase.Matches(text).Select(match => match.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var shipped = names.Where(known.Contains).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            var absent = names.Where(name => !known.Contains(name) && !NotAName.Contains(name))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
            var paths = FilePath.Matches(text)
                .Select(match => match.Groups[1].Value)
                .Where(path => CheckableExtensions.Contains(Path.GetExtension(path)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var missingPaths = paths.Where(path => !PathExists(root, path)).ToList();

            // A card can name a few things that are not tool names at all (an .editorconfig key, a table,
            // a renamed capability): one such name per four shipped tools is tolerated, beyond that the
            // card is asking for something that is genuinely absent.
            var tolerance = Math.Max(1, shipped.Count / 4);
            var verdict = shipped.Count >= 2 && missingPaths.Count == 0 && absent.Count <= tolerance
                ? "closure-candidate"
                : shipped.Count > 0
                    ? "partly-shipped"
                    : absent.Count > 0 || missingPaths.Count > 0
                        ? "open"
                        : "no-signal";

            var evidence = verdict switch
            {
                "closure-candidate" => absent.Count == 0
                    ? $"every name this card proposes exists in this build: {string.Join(", ", shipped)}"
                    : $"{shipped.Count} named tool(s) exist ({string.Join(", ", shipped)}); " +
                      $"the {absent.Count} remaining name(s) are not in the catalogue ({string.Join(", ", absent)}) — read the card before closing it",
                "partly-shipped" =>
                    $"{shipped.Count} named tool(s) exist ({string.Join(", ", shipped)}); " +
                    $"{absent.Count} name(s) do not ({string.Join(", ", absent)}), and {missingPaths.Count} path(s) are missing",
                "open" => "nothing it asks for was found in this build",
                _ => "the card names no tool and no file: check it by hand",
            };

            evidenceById[item.Id] = evidence;
            if (verdict == "closure-candidate") candidates.Add(item);

            checkedCards.Add(new BoardAuditCard(
                item.Id,
                item.Title,
                // Report the state the caller will find after a close, not the one before it.
                close && verdict == "closure-candidate" ? "done" : item.Status,
                verdict,
                shipped,
                absent,
                paths,
                missingPaths,
                evidence));
        }

        var closed = new List<BoardAuditClosed>();
        if (close && candidates.Count > 0)
        {
            foreach (var item in candidates)
            {
                var from = item.Status;
                var evidence = evidenceById[item.Id];

                item.Status = "done";
                item.Position = NextPosition(session, "done");
                item.UpdatedAt = now;

                Record(item, "status", from, "done", now);
                Comment(item, author ?? "board_audit", $"closed by board_audit: {evidence}", now);

                closed.Add(new BoardAuditClosed(item.Id, item.Title, from, evidence));
            }

            session.SaveChanges();
            Renumber(session, "done");
            session.SaveChanges();
        }

        return new BoardAuditResult
        {
            CheckedCount = checkedCards.Count,
            Closed = closed.Count,
            Candidates = candidates.Count,
            Note = close
                ? candidates.Count == 0
                    ? "Nothing was written: no open card is a closure candidate."
                    : "The closure candidates were moved to done, each with the evidence as a comment."
                : "Nothing was written. 'closure-candidate' means every name the card proposes exists in this build — " +
                  "read it with board_show, then close it with board_move{status: done, note: ...} or re-run " +
                  "board_audit{close: true}. 'partly-shipped' lists what is here and what is not.",
            Items = checkedCards,
            ClosedItems = closed,
        };
    });

    public Task<BoardImportResult> ImportAsync(IReadOnlyList<CardDraft> cards, string? existing)
    {
        if (cards is null || cards.Count == 0) return Fail<BoardImportResult>("At least one card is required.");

        var policy = (existing ?? "skip").Trim().ToLowerInvariant();
        if (policy is not ("skip" or "update" or "duplicate"))
            return Fail<BoardImportResult>("'existing' must be one of: skip (default), update, duplicate.");

        return With<BoardImportResult>(session =>
        {
            var imported = new List<BoardImportItem>();
            var updated = new List<BoardImportUpdate>();
            var skipped = new List<BoardImportSkip>();
            var errors = new List<BoardImportError>();

            for (var index = 0; index < cards.Count; index++)
            {
                var card = cards[index];
                if (string.IsNullOrWhiteSpace(card.Title))
                {
                    errors.Add(new BoardImportError(index, null, "A title is required."));
                    continue;
                }

                var title = card.Title.Trim();
                var column = NormalizeStatus(card.Status);
                if (column is null)
                {
                    errors.Add(new BoardImportError(index, title, StatusError(card.Status)));
                    continue;
                }

                var level = NormalizePriority(card.Priority);
                if (level is null)
                {
                    errors.Add(new BoardImportError(index, title, PriorityError(card.Priority)));
                    continue;
                }

                var now = DateTimeOffset.UtcNow;
                var current = FindByTitle(session, title);

                if (current is not null)
                {
                    if (policy == "skip")
                    {
                        skipped.Add(new BoardImportSkip(index, current.Id, title));
                        continue;
                    }

                    if (policy == "update")
                    {
                        var changes = new List<BoardChange>();
                        UpdateField(current, "description", card.Description, changes, now);
                        UpdateField(current, "status", column, changes, now);
                        UpdateField(current, "priority", level, changes, now);
                        UpdateField(current, "labels", Join(card.Labels), changes, now);
                        UpdateField(current, "assignee", card.Assignee, changes, now);
                        updated.Add(new BoardImportUpdate(index, current.Id, title, changes));
                        continue;
                    }
                }

                var item = new CardEntry
                {
                    Id = session.NextCardId++,
                    Title = title,
                    Description = card.Description,
                    Status = column,
                    Priority = level,
                    Labels = Split(Join(card.Labels)),
                    Assignee = card.Assignee,
                    Position = NextPosition(session, column),
                    CreatedAt = now,
                    UpdatedAt = now,
                };

                session.Cards.Add(item);
                Record(item, "created", null, column, now);
                imported.Add(new BoardImportItem(index, item.Id, title, column, level));
            }

            session.SaveChanges();

            return new BoardImportResult
            {
                Imported = imported.Count,
                Updated = updated.Count,
                Skipped = skipped.Count,
                Failed = errors.Count,
                Policy = policy,
                Items = imported,
                UpdatedItems = updated,
                SkippedItems = skipped,
                Errors = errors,
            };
        });
    }

    public Task<BoardExportResult> ExportAsync(string? status)
    {
        string? column = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            column = NormalizeStatus(status);
            if (column is null) return Fail<BoardExportResult>(StatusError(status));
        }

        return With<BoardExportResult>(session =>
        {
            var columns = column is null ? Statuses : [column];
            var markdown = new StringBuilder();
            markdown.AppendLine("# Board");
            var counts = new Dictionary<string, int>();

            foreach (var name in columns)
            {
                var rows = Items(session, name);
                counts[name] = rows.Count;
                markdown.AppendLine();
                markdown.AppendLine($"## {name} ({rows.Count})");

                if (rows.Count == 0)
                {
                    markdown.AppendLine();
                    markdown.AppendLine("_Empty._");
                    continue;
                }

                foreach (var row in rows)
                {
                    markdown.AppendLine();
                    var labels = row.Labels.Length == 0 ? string.Empty : " — `" + string.Join(", ", row.Labels) + "`";
                    var assignee = string.IsNullOrWhiteSpace(row.Assignee) ? string.Empty : $", {row.Assignee}";
                    markdown.AppendLine($"- **#{row.Id}** {row.Title} — {row.Priority}{assignee}{labels}");

                    if (!string.IsNullOrWhiteSpace(row.Description))
                    {
                        foreach (var line in row.Description.Split('\n'))
                            markdown.AppendLine("  " + line.TrimEnd('\r'));
                    }
                }
            }

            return new BoardExportResult { Markdown = markdown.ToString(), Counts = counts };
        });
    }

    // ── memory ───────────────────────────────────────────────────────────────

    /// <summary>How much of a body a list answer carries; a single topic is clipped the same way on purpose.</summary>
    private const int MemoryBodyLimit = 4000;

    private static readonly string[] MemoryKinds = ["fact", "decision", "constraint", "preference", "reference"];

    public Task<BoardMemoryResult> RememberAsync(string topic, string body, string? kind, string[]? labels,
        bool pinned, string? source)
    {
        var slug = NormalizeTopic(topic);
        if (slug is null)
            return Task.FromResult(BoardMemoryResult.Fail(
                topic ?? string.Empty, "A topic is required: letters, digits, '-', '.', '_' (e.g. 'sqlite-ef-linq')."));
        if (string.IsNullOrWhiteSpace(body))
            return Task.FromResult(BoardMemoryResult.Fail(slug, "The memory body is required."));

        var type = NormalizeKind(kind);
        if (type is null) return Task.FromResult(BoardMemoryResult.Fail(slug, KindError(kind)));

        var text = body.Trim();
        var origin = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
        var joined = Join(labels) ?? string.Empty;

        var folder = Folder();
        if (folder is null) return Task.FromResult(BoardMemoryResult.Fail(slug, NoStoreError));

        // The same note, in the same file, is the common case — the start-up import asks this of every
        // note it holds — so it is answered from that one file, without taking the folder. A file that
        // cannot be read, or a note that differs, goes through a session below.
        if (folder.TryReadNote(slug) is { Forgotten: false } held && SameNote(held, text, type, pinned, joined))
            return Task.FromResult(new BoardMemoryResult(false, true, held.Version, slug, held.Kind, false, null));

        return WithTyped(session =>
        {
            var now = DateTimeOffset.UtcNow;
            var current = FindNote(session, slug);
            var hasCurrent = current is not null && !current.Forgotten;

            // The same note is not a new version, whoever writes it and from whichever store: that is what makes
            // the import idempotent and a fact stated twice a no-op instead of a duplicate topic. The kind,
            // the labels and the pin are compared too, so a note whose metadata changed is a new version.
            if (current is not null && hasCurrent && SameNote(current, text, type, pinned, joined))
                return new BoardMemoryResult(false, true, current.Version, slug, current.Kind, false, null);

            var previousId = hasCurrent ? current!.Version : (int?)null;

            var note = current ?? new NoteEntry { Topic = slug };

            // The previous version keeps its text under the history marker: a reversed decision stays readable.
            if (hasCurrent)
            {
                note.History.Add(new NoteVersion(
                    current!.Version, current.Body, current.Kind, [.. current.Labels], current.Pinned, current.Source, current.UpdatedAt));
            }

            note.Body = text;
            note.Kind = type;
            note.Labels = Split(joined);
            note.Pinned = pinned;
            note.Source = origin;
            note.UpdatedAt = now;
            note.Forgotten = false;
            note.Version = current is null ? 1 : current.Version + 1;
            if (current is null) session.Notes.Add(note);

            session.SaveChanges();

            return new BoardMemoryResult(true, false, note.Version, slug, type, hasCurrent, previousId);
        }, error => BoardMemoryResult.Fail(slug, error));
    }

    public Task<BoardRecallResult> RecallAsync(string? topic, string? query, string? kind, string? label, bool pinnedOnly, int limit)
    {
        string? slug = null;
        if (!string.IsNullOrWhiteSpace(topic))
        {
            slug = NormalizeTopic(topic);
            if (slug is null) return Fail<BoardRecallResult>("A topic is letters, digits, '-', '.', '_'.");
        }

        string? type = null;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            type = NormalizeKind(kind);
            if (type is null) return Fail<BoardRecallResult>(KindError(kind));
        }

        var take = limit <= 0 ? 20 : Math.Min(limit, 200);
        var needle = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        var wantedLabel = string.IsNullOrWhiteSpace(label) ? null : label.Trim();

        return With<BoardRecallResult>(session =>
        {
            var current = session.Notes
                .Where(note => !note.Forgotten)
                .Where(note => slug is null || note.Topic == slug)
                .Where(note => type is null || note.Kind == type)
                .Where(note => !pinnedOnly || note.Pinned)
                .Where(note => needle is null || Contains(note.Topic, needle) || Contains(note.Body, needle))
                .Where(note => wantedLabel is null || note.Labels.Contains(wantedLabel, StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(note => note.Pinned)
                .ThenByDescending(note => note.UpdatedAt)
                .ThenByDescending(note => note.Version)
                .ToList();

            var items = current.Take(take).Select(note => new BoardMemoryItem(
                note.Version,
                note.Topic,
                note.Kind,
                [.. note.Labels],
                note.Pinned,
                note.Source,
                note.Body.Length,
                note.Body.Length > MemoryBodyLimit,
                note.UpdatedAt.ToUniversalTime().ToString("O"),
                Clip(note.Body, MemoryBodyLimit))).ToList();

            return new BoardRecallResult
            {
                Count = items.Count,
                Total = current.Count,
                Topic = slug,
                Query = query,
                Items = items,
                Hint = current.Count == 0
                    ? "No memory matches. Write one with board_remember{topic, body, kind} — a fact, a decision, a constraint — not in a chat message the next session never reads."
                    : "board_brief carries the pinned ones; board_forget{topic} retires a topic.",
            };
        });
    }

    public Task<BoardForgetResult> ForgetAsync(string topic)
    {
        var slug = NormalizeTopic(topic);
        if (slug is null) return Fail<BoardForgetResult>("A topic is letters, digits, '-', '.', '_'.");

        return With<BoardForgetResult>(session =>
        {
            var now = DateTimeOffset.UtcNow;
            var note = FindNote(session, slug);

            if (note is null || note.Forgotten)
            {
                return new BoardForgetResult
                {
                    Forgotten = false,
                    Topic = slug,
                    Note = "No current memory with this topic.",
                };
            }

            // The text is not lost: it moves under the history marker, and nothing is left current.
            note.History.Add(new NoteVersion(note.Version, note.Body, note.Kind, [.. note.Labels], note.Pinned, note.Source, note.UpdatedAt));
            note.Forgotten = true;
            note.Body = string.Empty;
            note.UpdatedAt = now;

            session.SaveChanges();
            return new BoardForgetResult
            {
                Forgotten = true,
                Topic = slug,
                Versions = 1,
                Note = "The version stays in the note's file as history and is not returned again.",
            };
        });
    }

    public Task<BoardTickResult> TickPlanAsync(int id, int[]? done, int[]? notDone)
    {
        if (id < 1) return Fail<BoardTickResult>("A valid item id is required.");

        return With<BoardTickResult>(session =>
        {
            var item = Find(session, id);
            if (item is null) return new BoardTickResult { Error = $"No board item with id {id}." };

            var lines = (item.Description ?? string.Empty).Split('\n');
            if (!lines.Any(IsChecklistLine))
            {
                return new BoardTickResult
                {
                    Error = $"Card {id} has no checklist. Create one with create_task_checklist{{title, steps}} " +
                            "or board_add{title, steps: [...]}.",
                };
            }

            var doneSet = new HashSet<int>(done ?? []);
            var notDoneSet = new HashSet<int>(notDone ?? []);
            var step = 0;
            var updated = 0;
            var doneCount = 0;

            for (var index = 0; index < lines.Length; index++)
            {
                if (!IsChecklistLine(lines[index])) continue;

                step++;
                var target = doneSet.Contains(step) ? true : notDoneSet.Contains(step) ? false : (bool?)null;
                if (target is not null)
                {
                    lines[index] = SetCheckbox(lines[index], target.Value);
                    updated++;
                }

                if (IsChecked(lines[index])) doneCount++;
            }

            item.Description = string.Join('\n', lines);
            item.UpdatedAt = DateTimeOffset.UtcNow;
            session.SaveChanges();

            return new BoardTickResult
            {
                Ticked = true,
                CardId = id,
                Updated = updated,
                TotalSteps = step,
                DoneCount = doneCount,
                Remaining = step - doneCount,
                AllDone = step > 0 && doneCount == step,
                Content = item.Description,
            };
        });
    }

    private static CardEntry? Find(BoardSession session, int id) => session.Cards.FirstOrDefault(card => card.Id == id);

    private static NoteEntry? FindNote(BoardSession session, string topic) =>
        session.Notes.FirstOrDefault(note => string.Equals(note.Topic, topic, StringComparison.OrdinalIgnoreCase));

    private static CardEntry? FindByTitle(BoardSession session, string title) =>
        session.Cards
            .Where(card => card.Title == title)
            .OrderBy(card => card.Id)
            .FirstOrDefault();

    /// <summary>Set one field when the draft supplies it, and record the history entry when it actually changes.</summary>
    private static void UpdateField(CardEntry item, string field, string? value, List<BoardChange> changes, DateTimeOffset at)
    {
        if (value is null) return;

        var (old, set) = FieldAccess(item, field);
        if (string.Equals(old, value, StringComparison.Ordinal)) return;

        set(value);
        item.UpdatedAt = at;
        Record(item, field, old, value, at);
        changes.Add(new BoardChange(field, old, value));
    }

    /// <summary>
    /// The field a board field names, as text: callers keep passing a field name and a string value, and
    /// the labels — the one field that is a list — are spelled as the comma-joined string they always were.
    /// </summary>
    private static (string? Old, Action<string?> Set) FieldAccess(CardEntry item, string field) => field switch
    {
        "title" => (item.Title, value => item.Title = value!),
        "description" => (item.Description, value => item.Description = value),
        "status" => (item.Status, value => item.Status = value!),
        "priority" => (item.Priority, value => item.Priority = value!),
        "labels" => (item.Labels.Count == 0 ? null : string.Join(',', item.Labels), value => item.Labels = Split(value)),
        "assignee" => (item.Assignee, value => item.Assignee = value),
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Unknown board field."),
    };

    // ── reading ──────────────────────────────────────────────────────────────

    /// <summary>The JSON shape of one item, shared by every read path so the responses cannot drift apart.</summary>
    private static BoardCard Shape(CardEntry item, int commentCount) => new(
        item.Id,
        item.Title,
        item.Description,
        item.Status,
        item.Priority,
        [.. item.Labels],
        item.Assignee,
        item.Position,
        item.CreatedAt.ToUniversalTime().ToString("O"),
        item.UpdatedAt.ToUniversalTime().ToString("O"),
        commentCount);

    private static List<BoardCard> Items(BoardSession session, string status) =>
        session.Cards
            .Where(card => card.Status == status)
            .OrderBy(card => card.Position)
            .ThenBy(card => card.Id)
            .Select(card => Shape(card, card.Comments.Count))
            .ToList();

    /// <summary>One card as the brief shows it: identity, age and signals — never the whole description.</summary>
    private static BoardBriefCard One(CardEntry item, Dictionary<int, int> comments, DateTimeOffset now, int staleDays) =>
        new(
            item.Id,
            item.Title,
            item.Status,
            item.Priority,
            [.. item.Labels],
            item.Assignee,
            Days(item.CreatedAt, now),
            Days(item.UpdatedAt, now),
            Days(item.UpdatedAt, now) > staleDays,
            comments.GetValueOrDefault(item.Id));

    /// <summary>The order a person would pick work up in, from a column's point of view.</summary>
    private static int StatusRank(string status) => status switch
    {
        "in_progress" => 0,
        "review" => 1,
        "todo" => 2,
        "backlog" => 3,
        _ => 4,
    };

    private static int PriorityRank(string priority) => priority switch
    {
        "highest" => 0,
        "high" => 1,
        "medium" => 2,
        "low" => 3,
        _ => 4,
    };

    private static int Days(DateTimeOffset from, DateTimeOffset to) =>
        Math.Max(0, (int)Math.Floor((to - from).TotalDays));

    private static bool Contains(string text, string needle) => text.Contains(needle, StringComparison.OrdinalIgnoreCase);

    /// <summary>The solution folder: the parent of the store's .visualMCP directory.</summary>
    private string? SolutionRoot()
    {
        var directory = _store.EnsureStoreDirectory();
        if (string.IsNullOrWhiteSpace(directory)) return null;

        var store = Path.GetDirectoryName(directory);
        return store is null ? null : Path.GetDirectoryName(store);
    }

    private static bool PathExists(string? root, string path)
    {
        if (root is null) return true; /* no root to check against: never report a path as missing */
        var candidate = Path.IsPathRooted(path) ? path : Path.Combine(root, path.Replace('\\', Path.DirectorySeparatorChar));
        return File.Exists(candidate) || Directory.Exists(candidate);
    }

    // ── writing helpers ──────────────────────────────────────────────────────
    private static int NextPosition(BoardSession session, string status)
    {
        var highest = session.Cards
            .Where(card => card.Status == status)
            .Select(card => (int?)card.Position)
            .Max();

        return (highest ?? -1) + 1;
    }

    /// <summary>Rewrite one column's positions to 0..n-1, so a move never leaves holes or ties.</summary>
    private static void Renumber(BoardSession session, string status)
    {
        var items = session.Cards
            .Where(card => card.Status == status)
            .OrderBy(card => card.Position)
            .ThenBy(card => card.Id)
            .ToList();

        for (var index = 0; index < items.Count; index++)
            items[index].Position = index;
    }

    private static void Record(CardEntry item, string field, string? oldValue, string? newValue, DateTimeOffset at) =>
        item.History.Add(new HistoryEntry(field, oldValue, newValue, at));

    private static CommentEntry Comment(CardEntry item, string? author, string body, DateTimeOffset at)
    {
        var comment = new CommentEntry(item.Comments.Select(entry => entry.Id).DefaultIfEmpty(0).Max() + 1, author, body, at);
        item.Comments.Add(comment);
        return comment;
    }

    // ── plumbing ─────────────────────────────────────────────────────────────

    /// <summary>The board's folder under the workspace's store, or null when the workspace has none.</summary>
    private BoardFolder? Folder()
    {
        var directory = _store.EnsureStoreDirectory();
        return directory is null ? null : new BoardFolder(Path.Combine(directory, "board"));
    }

    /// <summary>
    /// Runs one operation in a session on the folder — the folder taken, the files read, the changes
    /// written back — and turns a folder that cannot be used into the operation's refusal.
    /// </summary>
    private async Task<T> With<T>(Func<BoardSession, T> work) where T : BoardResult, new()
    {
        var folder = Folder();
        if (folder is null) return new T { Error = NoStoreError };

        try
        {
            using var session = await folder.OpenAsync().ConfigureAwait(false);
            var result = work(session);
            if (session.Problems.Count > 0) result.Problems = [.. session.Problems];
            return result;
        }
        catch (Exception exception) when (IsFolderFailure(exception))
        {
            return new T { Error = $"Board folder error: {exception.Message}", Folder = folder.Root };
        }
    }

    /// <summary>Like <see cref="With"/>, for a typed answer: a folder failure is turned into <paramref name="failure"/>.</summary>
    private async Task<T> WithTyped<T>(Func<BoardSession, T> work, Func<string, T> failure)
    {
        var folder = Folder();
        if (folder is null) return failure(NoStoreError);

        try
        {
            using var session = await folder.OpenAsync().ConfigureAwait(false);
            return work(session);
        }
        catch (Exception exception) when (IsFolderFailure(exception))
        {
            return failure($"Board folder error: {exception.Message}");
        }
    }

    /// <summary>Like <see cref="With"/>, but an unavailable or empty board is null instead of an error object.</summary>
    private async Task<BoardSummary?> TryRead(Func<BoardSession, BoardSummary?> work)
    {
        var folder = Folder();
        if (folder is null) return null;

        try
        {
            using var session = await folder.OpenAsync().ConfigureAwait(false);
            return work(session);
        }
        catch (Exception exception) when (IsFolderFailure(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// What can go wrong with a folder: a file that cannot be read or written, one that is not what it
    /// claims to be, a legacy database that cannot be opened. Anything else is a bug and propagates.
    /// </summary>
    private static bool IsFolderFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SqliteException or JsonException;

    private static Task<T> Fail<T>(string error) where T : BoardResult, new() =>
        Task.FromResult(new T { Error = error });

    private static string? NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status)) return Statuses[0];
        var candidate = status.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
        return Statuses.FirstOrDefault(s => s == candidate);
    }

    private static string? NormalizePriority(string? priority)
    {
        if (string.IsNullOrWhiteSpace(priority)) return "medium";
        var candidate = priority.Trim().ToLowerInvariant();
        return Priorities.FirstOrDefault(p => p == candidate);
    }

    private static string StatusError(string? status) =>
        $"'{status}' is not a column. Use one of: {string.Join(", ", Statuses)}.";

    private static string PriorityError(string? priority) =>
        $"'{priority}' is not a priority. Use one of: {string.Join(", ", Priorities)}.";

    /// <summary>The labels spelled as the board always spelled them: a comma-joined string, null for none.</summary>
    private static string? Join(string[]? labels) =>
        labels is null || labels.Length == 0
            ? null
            : string.Join(',', labels.Where(label => !string.IsNullOrWhiteSpace(label)).Select(label => label.Trim()));

    private static List<string> Split(string? labels) =>
        string.IsNullOrWhiteSpace(labels)
            ? []
            : labels.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static bool SameNote(NoteEntry note, string body, string kind, bool pinned, string labels) =>
        string.Equals(note.Body, body, StringComparison.Ordinal)
        && string.Equals(note.Kind, kind, StringComparison.Ordinal)
        && note.Pinned == pinned
        && string.Join(',', note.Labels) == labels;

    // ── memory and checklist helpers ─────────────────────────────────────────

    /// <summary>A topic is a slug: lowercase, letters/digits, and '-', '.', '_' between them.</summary>
    private static string? NormalizeTopic(string? topic)
    {
        if (string.IsNullOrWhiteSpace(topic)) return null;

        var chars = topic.Trim().ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) || character is '-' or '.' or '_' ? character : '-')
            .ToArray();

        var slug = new string(chars);
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        slug = slug.Trim('-', '.', '_');
        return slug.Length == 0 ? null : slug;
    }

    private static string? NormalizeKind(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return "fact";
        var candidate = kind.Trim().ToLowerInvariant();
        return MemoryKinds.FirstOrDefault(value => value == candidate);
    }

    private static string KindError(string? kind) =>
        $"'{kind}' is not a memory kind. Use one of: {string.Join(", ", MemoryKinds)}.";

    private static string Clip(string text, int limit) =>
        text.Length <= limit ? text : text[..limit];

    /// <summary>
    /// The card body: the description as given, then the steps as a GFM checklist. This is what makes a plan a
    /// card instead of a file, and what <see cref="TickPlanAsync"/> ticks.
    /// </summary>
    private static string? ComposeDescription(string? description, string[]? steps)
    {
        var plan = steps is { Length: > 0 }
            ? string.Join('\n', steps
                .Where(step => !string.IsNullOrWhiteSpace(step))
                .Select(step => "- [ ] " + step.Trim()))
            : null;

        if (string.IsNullOrWhiteSpace(description)) return plan;
        return plan is null ? description : description.TrimEnd() + "\n\n" + plan;
    }

    private static bool IsChecklistLine(string line)
    {
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("- [ ] ", StringComparison.Ordinal)
            || trimmed.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsChecked(string line) =>
        line.TrimStart().StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase);

    private static string SetCheckbox(string line, bool isDone)
    {
        var start = line.IndexOf('[', StringComparison.Ordinal);
        var end = line.IndexOf(']', StringComparison.Ordinal);
        if (start < 0 || end <= start) return line;
        return line[..start] + (isDone ? "[x]" : "[ ]") + line[(end + 1)..];
    }
}
