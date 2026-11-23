namespace Snitch.Languages.WebMarkup;

/// <summary>What a markup operation reports: the outcome, or the reason there is none.</summary>
public abstract record MarkupResult
{
    /// <summary>The refusal, when the request could not be served.</summary>
    public string? Error { get; init; }

    /// <summary>What the numbers mean, when a note adds something the fields do not say.</summary>
    public string? Note { get; init; }
}

/// <summary>A refused markup request, with the rule catalogue when an unknown rule was named.</summary>
public sealed record MarkupFailure : MarkupResult
{
    /// <summary>The rules the scanner knows, when the request named one it does not.</summary>
    public List<MarkupRuleRow>? Rules { get; init; }
}

/// <summary>One rule of the catalogue: its id and what a finding proves.</summary>
public sealed record MarkupRuleRow(string Id, string Proves);

/// <summary>What one scanned page or stylesheet holds.</summary>
public sealed record MarkupFileRow(
    string File, string Kind, int Lines, int Elements, int Ids, int DuplicateIds, int Classes, int Selectors,
    int Findings);

/// <summary>What the markup files are: element, id and rule counts per file.</summary>
public sealed record MarkupInventoryResult : MarkupResult
{
    public string? Root { get; init; }
    public string? Kind { get; init; }
    public int? FileCount { get; init; }
    public bool? Truncated { get; init; }
    public int? MaxFiles { get; init; }
    public int? TotalFindings { get; init; }
    public List<MarkupFileRow>? Files { get; init; }
    public string? Hint { get; init; }
}

/// <summary>The findings, split by severity.</summary>
public sealed record MarkupSeverityCounts(int Error, int Warning, int Info);

/// <summary>The findings of the rule set, filtered by severity and rule id.</summary>
public sealed record MarkupAnalyzeResult : MarkupResult
{
    public string? Root { get; init; }
    public string? Kind { get; init; }
    public int? FilesAnalyzed { get; init; }
    public bool? FilesTruncated { get; init; }
    public string? MinSeverity { get; init; }
    public string? Rule { get; init; }
    public int? FindingCount { get; init; }
    public MarkupSeverityCounts? Counts { get; init; }
    public Dictionary<string, int>? ByRule { get; init; }
    public List<MarkupFinding>? Findings { get; init; }
    public bool? Truncated { get; init; }
}
