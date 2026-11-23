namespace Snitch.Languages.CSharp.Inspections;

/// <summary>One answer of the warm analysis loop: its state, one run, or the cached findings.</summary>
public abstract record BackgroundAnalysisResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

public sealed record BackgroundAnalysisLoopResult : BackgroundAnalysisResult
{
    public bool? Running { get; init; }
    public int? IntervalSeconds { get; init; }
}

public sealed record BackgroundAnalysisStatusResult : BackgroundAnalysisResult
{
    public bool? Running { get; init; }
    public int? IntervalSeconds { get; init; }
    public string? LastRunUtc { get; init; }
    public long? LastRunMs { get; init; }
    public int? Findings { get; init; }
    public string? LastError { get; init; }
    public string? InspectedSolution { get; init; }
}

public sealed record BackgroundAnalysisRunResult : BackgroundAnalysisResult
{
    public bool? Ran { get; init; }
    public string? Solution { get; init; }
    public int? Findings { get; init; }
    public Dictionary<string, int>? BySeverity { get; init; }
    public long? ElapsedMs { get; init; }
    public bool? Running { get; init; }
}

public sealed record BackgroundAnalysisFindingRow(
    string Inspection, string Severity, string Message, string Project, string File, int Line, int Column);

public sealed record BackgroundAnalysisFindingsResult : BackgroundAnalysisResult
{
    public bool? Cached { get; init; }
    public string? LastRunUtc { get; init; }
    public int? Total { get; init; }
    public Dictionary<string, int>? BySeverity { get; init; }
    public Dictionary<string, int>? ByInspection { get; init; }
    public List<BackgroundAnalysisFindingRow>? Findings { get; init; }
    public bool? Truncated { get; init; }
}
