namespace Snitch.Search;

/// <summary>One answer of the full-text index: a build, a search, the status or the document list.</summary>
public abstract record SearchResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

/// <summary>A refusal: no root, an index SQLite could not open, or a query FTS5 rejected.</summary>
public sealed record SearchFailure : SearchResult
{
    public string? Query { get; init; }
    public string? Expression { get; init; }
}

public sealed record TextIndexBuildResult : SearchResult
{
    public string? Root { get; init; }
    public string? Database { get; init; }
    public int? Indexed { get; init; }
    public int? Refreshed { get; init; }
    public int? Unchanged { get; init; }
    public int? Removed { get; init; }
    public int? Skipped { get; init; }
    public long? SkippedBytes { get; init; }
    public int? Documents { get; init; }
    public long? Lines { get; init; }
    public long? ElapsedMs { get; init; }
}

public sealed record SearchHitRow(
    string File,
    int Line,
    string Text,
    List<TextContextLine>? Context,
    double Score);

public sealed record SearchFileRow(string File, int Matches);

public sealed record SearchIndexSummary(int Documents, long Lines, string? Newest);

public sealed record TextSearchResult : SearchResult
{
    public string? Query { get; init; }
    public string? Expression { get; init; }
    public int? MatchCount { get; init; }
    public List<SearchHitRow>? Hits { get; init; }
    public List<SearchFileRow>? Files { get; init; }
    public SearchIndexSummary? Index { get; init; }
    public TextIndexBuildResult? Built { get; init; }
    public bool? Truncated { get; init; }
}

public sealed record TextIndexStatusResult : SearchResult
{
    public bool? Available { get; init; }
    public string? Reason { get; init; }
    public string? Database { get; init; }
    public int? Documents { get; init; }
    public long? Lines { get; init; }
    public int? Source { get; init; }
    public int? Documentation { get; init; }
    public int? Decompiled { get; init; }
    public string? Newest { get; init; }
}

public sealed record TextIndexDocumentSummary(string File, string Kind, int Lines, DateTimeOffset IndexedAt);

public sealed record TextIndexDocumentsResult : SearchResult
{
    public string? Kind { get; init; }
    public int? Count { get; init; }
    public List<TextIndexDocumentSummary>? Documents { get; init; }
}
