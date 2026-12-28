namespace Snitch.Planning;

/// <summary>
/// The typed results of the board service. Same convention as the git, debugger and docker records:
/// every member nullable, the MCP serializer drops nulls so each branch keeps its wire shape, and a
/// refusal is the record with only <see cref="Error"/> (plus the folder that failed) set.
/// </summary>
public abstract record BoardResult
{
    public string? Error { get; init; }

    /// <summary>The board folder an error belongs to.</summary>
    public string? Folder { get; init; }

    /// <summary>
    /// Files in the folder that could not be read as part of the board (or hold a second card with an id
    /// another file already has): the operation went on without them. Set only when there are any.
    /// </summary>
    public List<string>? Problems { get; set; }
}

/// <summary>One card as every read path shows it, so the responses cannot drift apart.</summary>
public sealed record BoardCard(
    int Id, string Title, string? Description, string Status, string Priority, string[] Labels,
    string? Assignee, int Position, string CreatedAt, string UpdatedAt, int CommentCount);

/// <summary>One card as the brief shows it: identity, age and signals, never the whole description.</summary>
public sealed record BoardBriefCard(
    int Id, string Title, string Status, string Priority, string[] Labels, string? Assignee,
    int AgeDays, int IdleDays, bool Stale, int CommentCount);

public sealed record BoardComment(int Id, string? Author, string Body, string CreatedAt);

public sealed record BoardHistoryEntry(string Field, string? From, string? To, string At);

public sealed record BoardChange(string Field, string? From, string? To);

public sealed record BoardAddResult : BoardResult
{
    public bool? Added { get; init; }
    public int? Id { get; init; }
    public string? Status { get; init; }
    public string? Priority { get; init; }
    public int? Position { get; init; }
    public int? StepCount { get; init; }
    public BoardCard? Item { get; init; }
}

public sealed record BoardUpdateResult : BoardResult
{
    public bool? Updated { get; init; }
    public int? Id { get; init; }
    public List<BoardChange>? Changes { get; init; }
    public string? Note { get; init; }
    public BoardCard? Item { get; init; }
}

public sealed record BoardMoveResult : BoardResult
{
    public bool? Moved { get; init; }
    public int? Id { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }
    public int? Position { get; init; }
    public string? Note { get; init; }
    public BoardCard? Item { get; init; }
}

public sealed record BoardMovedCard(int Id, string? From, int Position);

public sealed record BoardMoveManyResult : BoardResult
{
    public int? Moved { get; init; }
    public string? To { get; init; }
    public List<int>? Ids { get; init; }
    public List<int>? Missing { get; init; }
    public string? Note { get; init; }
    public List<BoardMovedCard>? Cards { get; init; }
}

public sealed record BoardCommentResult : BoardResult
{
    public bool? Commented { get; init; }
    public int? Item { get; init; }
    public BoardComment? Comment { get; init; }
    public int? CommentCount { get; init; }
}

public sealed record BoardDeleteResult : BoardResult
{
    public bool? Deleted { get; init; }
    public int? Id { get; init; }
    public BoardCard? Item { get; init; }
}

public sealed record BoardShowResult : BoardResult
{
    public BoardCard? Item { get; init; }
    public List<BoardComment>? Comments { get; init; }
    public List<BoardHistoryEntry>? History { get; init; }
}

public sealed record BoardFilters(string? Status, string? Priority, string? Assignee, string? Label, string? Text);

public sealed record BoardListResult : BoardResult
{
    public int? Count { get; init; }
    public BoardFilters? Filters { get; init; }
    public List<BoardCard>? Items { get; init; }
}

public sealed record BoardColumn(string Status, int Count, List<BoardCard> Items);

public sealed record BoardBoardResult : BoardResult
{
    public List<BoardColumn>? Columns { get; init; }
    public Dictionary<string, int>? Totals { get; init; }
    public int? ItemCount { get; init; }
    public double? DoneShare { get; init; }
    public string? Note { get; init; }
}

public sealed record BoardAttention(
    int Id, string Title, string Status, int IdleDays, int CommentCount, string Reason);

public sealed record BoardMemoryRecent(string Topic, string? Kind, bool Pinned, string Body);

public sealed record BoardMemoryBlock(int Count, int Pinned, List<BoardMemoryRecent> Recent, string Hint);

public sealed record BoardBriefResult : BoardResult
{
    public string? Source { get; init; }
    public Dictionary<string, int>? Totals { get; init; }
    public int? OpenCount { get; init; }
    public int? ItemCount { get; init; }
    public double? DoneShare { get; init; }
    public BoardBriefCard? Next { get; init; }
    public List<BoardBriefCard>? Open { get; init; }
    public List<BoardAttention>? Attention { get; init; }
    public BoardMemoryBlock? Memory { get; init; }
    public int? StaleAfterDays { get; init; }
    public string? NextCall { get; init; }
}

public sealed record BoardAuditCard(
    int Id, string Title, string Status, string Verdict, List<string> ShippedTools, List<string> AbsentNames,
    List<string> CheckedPaths, List<string> MissingPaths, string Evidence);

public sealed record BoardAuditClosed(int Id, string Title, string? From, string Evidence);

public sealed record BoardAuditResult : BoardResult
{
    public int? CheckedCount { get; init; }
    public int? Closed { get; init; }
    public int? Candidates { get; init; }
    public string? Note { get; init; }
    public List<BoardAuditCard>? Items { get; init; }
    public List<BoardAuditClosed>? ClosedItems { get; init; }
}

public sealed record BoardImportItem(int Index, int Id, string Title, string Status, string Priority);

public sealed record BoardImportUpdate(int Index, int Id, string Title, List<BoardChange> Changes);

public sealed record BoardImportSkip(int Index, int Id, string Title);

public sealed record BoardImportError(int Index, string? Title, string Error);

public sealed record BoardImportResult : BoardResult
{
    public int? Imported { get; init; }
    public int? Updated { get; init; }
    public int? Skipped { get; init; }
    public int? Failed { get; init; }
    public string? Policy { get; init; }
    public List<BoardImportItem>? Items { get; init; }
    public List<BoardImportUpdate>? UpdatedItems { get; init; }
    public List<BoardImportSkip>? SkippedItems { get; init; }
    public List<BoardImportError>? Errors { get; init; }
}

public sealed record BoardExportResult : BoardResult
{
    public string? Markdown { get; init; }
    public Dictionary<string, int>? Counts { get; init; }
}

public sealed record BoardMemoryItem(
    int Id, string Topic, string? Kind, string[] Labels, bool Pinned, string? Source, int Chars,
    bool Truncated, string UpdatedAt, string Body);

public sealed record BoardRecallResult : BoardResult
{
    public int? Count { get; init; }
    public int? Total { get; init; }
    public string? Topic { get; init; }
    public string? Query { get; init; }
    public List<BoardMemoryItem>? Items { get; init; }
    public string? Hint { get; init; }
}

public sealed record BoardForgetResult : BoardResult
{
    public bool? Forgotten { get; init; }
    public string? Topic { get; init; }
    public int? Versions { get; init; }
    public string? Note { get; init; }
}

public sealed record BoardTickResult : BoardResult
{
    public bool? Ticked { get; init; }
    public int? CardId { get; init; }
    public int? Updated { get; init; }
    public int? TotalSteps { get; init; }
    public int? DoneCount { get; init; }
    public int? Remaining { get; init; }
    public bool? AllDone { get; init; }
    public string? Content { get; init; }
}
