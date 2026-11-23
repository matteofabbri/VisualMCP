namespace Snitch.Languages.CSharp.Analysis;

/// <summary>What a one-shot analysis report is: the report, or the reason there is none.</summary>
public abstract record AnalysisReportResult
{
    public string? Error { get; init; }
}

/// <summary>The error, warning and total counts of a diagnostics report.</summary>
public sealed record DiagnosticsSummary(int Errors, int Warnings, int Total);

/// <summary>One compiler diagnostic, with the position the caller reports.</summary>
public sealed record DiagnosticRow(
    string Project, string Severity, string Id, string Message, string? FilePath, int? Line, int? Column);

/// <summary>The compiler report: every diagnostic at or above the requested severity.</summary>
public sealed record DiagnosticsReportResult : AnalysisReportResult
{
    public string? ProjectFilter { get; init; }
    public string? MinSeverity { get; init; }
    public DiagnosticsSummary? Summary { get; init; }
    public List<DiagnosticRow>? Diagnostics { get; init; }
}

/// <summary>One project's place in the dependency graph.</summary>
public sealed record DependencyProjectRow(string Name, List<string> DependsOn, List<string> DependedOnBy);

/// <summary>The project-level dependency graph: edges, cycles and the roots nothing depends on.</summary>
public sealed record DependenciesReportResult : AnalysisReportResult
{
    public int? ProjectCount { get; init; }
    public int? EdgeCount { get; init; }
    public List<string>? RootProjects { get; init; }
    public List<List<string>>? Cycles { get; init; }
    public bool? HasCycles { get; init; }
    public List<DependencyProjectRow>? Projects { get; init; }
}

/// <summary>One security finding, with its CWE and the position the caller reports.</summary>
public sealed record SecurityFindingRow(
    string IssueKind, string Severity, string? Cwe, string Detail, string Project, string FilePath, int Line);

/// <summary>One piece of unreachable code, with the position the caller reports.</summary>
public sealed record DeadCodeFindingRow(string Kind, string Detail, string Project, string FilePath, int Line);

/// <summary>The dead-code report: findings grouped by kind.</summary>
public sealed record DeadCodeReportResult : AnalysisReportResult
{
    public string? ProjectFilter { get; init; }
    public int? TotalFindings { get; init; }
    public Dictionary<string, int>? ByKind { get; init; }
    public List<DeadCodeFindingRow>? Findings { get; init; }
}

/// <summary>The security report: findings grouped by severity and by issue kind.</summary>
public sealed record SecurityReportResult : AnalysisReportResult
{
    public string? ProjectFilter { get; init; }
    public int? TotalFindings { get; init; }
    public Dictionary<string, int>? BySeverity { get; init; }
    public Dictionary<string, int>? ByKind { get; init; }
    public List<SecurityFindingRow>? Findings { get; init; }
}
