namespace Snitch.Languages.JavaScript;

/// <summary>One answer of the JavaScript/TypeScript scanning surface: the inventory or the findings.</summary>
public abstract record JavaScriptScanResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

public sealed record JavaScriptScanFailure : JavaScriptScanResult
{
    public List<JavaScriptRuleRow>? Rules { get; init; }
}

public sealed record JavaScriptRuleRow(string Id, string Proves);

public sealed record JsFileRow(
    string File,
    int Lines,
    bool TypeScript,
    bool Jsx,
    int Imports,
    int ResolvedImports,
    int ExternalImports,
    int UnresolvedImports,
    List<string> Modules,
    List<string> DependsOn,
    List<string> Exports,
    int Functions,
    int Classes,
    int Findings);

public sealed record JavaScriptEdge(string From, string To);

public sealed record JavaScriptModuleGraph(
    int NodeCount,
    int EdgeCount,
    List<JavaScriptEdge> Edges,
    bool EdgesTruncated,
    int CycleCount,
    List<List<string>> Cycles,
    bool CyclesTruncated,
    bool CyclesSkipped);

public sealed record JavaScriptInventoryResult : JavaScriptScanResult
{
    public string? Root { get; init; }
    public int? FileCount { get; init; }
    public bool? Truncated { get; init; }
    public int? MaxFiles { get; init; }
    public int? TotalImports { get; init; }
    public int? TotalUnresolvedImports { get; init; }
    public int? TotalExternalImports { get; init; }
    public int? TotalFindings { get; init; }
    public JavaScriptModuleGraph? ModuleGraph { get; init; }
    public List<JsFileRow>? Files { get; init; }
    public string? Hint { get; init; }
}

public sealed record JavaScriptSeverityCounts(int Error, int Warning, int Info);

public sealed record JavaScriptAnalyzeResult : JavaScriptScanResult
{
    public string? Root { get; init; }
    public int? FilesAnalyzed { get; init; }
    public bool? FilesTruncated { get; init; }
    public string? MinSeverity { get; init; }
    public string? Rule { get; init; }
    public int? FindingCount { get; init; }
    public JavaScriptSeverityCounts? Counts { get; init; }
    public Dictionary<string, int>? ByRule { get; init; }
    public List<JsFinding>? Findings { get; init; }
    public bool? Truncated { get; init; }
}
