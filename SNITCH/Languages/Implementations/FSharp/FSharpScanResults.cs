namespace Snitch.Languages.FSharp;

/// <summary>One answer of the F# scanning surface: the inventory or the findings.</summary>
public abstract record FSharpScanResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

public sealed record FSharpScanFailure : FSharpScanResult
{
    public List<FSharpRuleRow>? Rules { get; init; }
}

public sealed record FSharpRuleRow(string Id, string Proves);

public sealed record FSharpFileRow(
    string File,
    int Lines,
    List<string> Modules,
    List<string> Types,
    List<string> Functions,
    int Opens,
    int Findings);

public sealed record FSharpInventoryResult : FSharpScanResult
{
    public string? Root { get; init; }
    public int? FileCount { get; init; }
    public bool? Truncated { get; init; }
    public int? MaxFiles { get; init; }
    public int? TotalFindings { get; init; }
    public List<FSharpFileRow>? Files { get; init; }
    public string? Hint { get; init; }
}

public sealed record SeverityCounts(int Error, int Warning, int Info);

public sealed record FSharpAnalyzeResult : FSharpScanResult
{
    public string? Root { get; init; }
    public int? FilesAnalyzed { get; init; }
    public bool? FilesTruncated { get; init; }
    public string? MinSeverity { get; init; }
    public string? Rule { get; init; }
    public int? FindingCount { get; init; }
    public SeverityCounts? Counts { get; init; }
    public Dictionary<string, int>? ByRule { get; init; }
    public List<FSharpFinding>? Findings { get; init; }
    public bool? Truncated { get; init; }
}
