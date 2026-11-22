namespace Snitch.Execution;

/// <summary>
/// The typed results of the MSBuild binary-log analysis: the build that generated the log, the
/// summary facts, the slowest projects and targets, the diagnostics and the project graph.
/// </summary>
public sealed record BinlogAnalysisResult
{
    public string? Error { get; init; }
    public string? Binlog { get; init; }
    public bool? GeneratedByThisCall { get; init; }
    public bool? Generated { get; init; }
    public BinlogBuildInfo? Build { get; init; }
    public BinlogSummary? Summary { get; init; }
    public List<BinlogProjectTiming>? SlowestProjects { get; init; }
    public List<BinlogTargetTiming>? SlowestTargets { get; init; }
    public List<BinlogTargetTotal>? TargetTotals { get; init; }
    public List<BinlogDiagnostic>? Errors { get; init; }
    public List<BinlogDiagnostic>? Warnings { get; init; }
    public BinlogGraph? Graph { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
    public IEnumerable<string>? KnownProjects { get; init; }
    public string? Note { get; init; }
}

public sealed record BinlogBuildInfo(int ExitCode, long DurationMs, string? Output);

public sealed record BinlogSummary(
    bool Succeeded, long DurationMs, DateTime? StartTime, DateTime? EndTime, int Projects, int Targets, int Errors,
    int Warnings);

public sealed record BinlogProjectTiming(
    string Project, string? File, long DurationMs, bool Succeeded, string? Parent, int Targets);

public sealed record BinlogTargetTiming(string Project, string Target, long DurationMs, bool Succeeded);

public sealed record BinlogTargetTotal(string Target, int Runs, long TotalMs, long AverageMs);

public sealed record BinlogDiagnostic(
    string Project, string? File, int Line, int Column, string? Code, string? Message);

public sealed record BinlogEdge(string From, string To);

public sealed record BinlogGraph(List<string> Nodes, List<BinlogEdge> Edges);

/// <summary>
/// The typed results of the saved run configurations: the list, the upsert and the delete, plus the
/// problem a resolve reports (the file it read and the names that exist).
/// </summary>
public abstract record RunConfigurationResult
{
    public string? Error { get; init; }
}

/// <summary>A refusal that belongs to no single operation (an unknown action, a missing argument).</summary>
public sealed record RunConfigurationFailure : RunConfigurationResult;

public sealed record RunConfigurationRow(
    string Name, string? Project, string? Args, string? Configuration, bool NoBuild,
    Dictionary<string, string>? Environment);

public sealed record RunConfigurationListResult : RunConfigurationResult
{
    public string? ConfigsPath { get; init; }
    public bool? Exists { get; init; }
    public List<RunConfigurationRow>? Configs { get; init; }
    public string? Note { get; init; }
}

public sealed record RunConfigurationSaveResult : RunConfigurationResult
{
    public bool? Saved { get; init; }
    public bool? Replaced { get; init; }
    public string? Name { get; init; }
    public string? ConfigsPath { get; init; }
    public RunConfigurationRow? Config { get; init; }
    public string? Next { get; init; }
    public IEnumerable<string>? KnownProjects { get; init; }
}

public sealed record RunConfigurationDeleteResult : RunConfigurationResult
{
    public bool? Removed { get; init; }
    public string? Name { get; init; }
    public string? ConfigsPath { get; init; }
    public List<string>? Remaining { get; init; }
}

/// <summary>Why a configuration name did not resolve; <c>run_project</c> passes it through.</summary>
public sealed record RunConfigurationProblem
{
    public string? Error { get; init; }
    public string? ConfigsPath { get; init; }
    public List<string>? KnownConfigs { get; init; }
}

/// <summary>
/// The typed results of the evaluated-MSBuild view and its write side. A refusal is the record with
/// only <see cref="Error"/> (plus the names that exist, when the project itself was the problem) set.
/// </summary>
public abstract record ProjectPropertyResult
{
    public string? Error { get; init; }
    public IEnumerable<string>? KnownProjects { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
}

/// <summary>A refusal that belongs to no single action (an unknown action, a missing argument).</summary>
public sealed record ProjectPropertyFailure : ProjectPropertyResult;

public sealed record ProjectPropertyGetResult : ProjectPropertyResult
{
    public string? Project { get; init; }
    public string? ProjectPath { get; init; }
    public long? DurationMs { get; init; }
    public Dictionary<string, string?>? Properties { get; init; }
    public Dictionary<string, System.Text.Json.JsonElement>? Items { get; init; }
    public string? Note { get; init; }
}

public sealed record ProjectPropertySetResult : ProjectPropertyResult
{
    public string? File { get; init; }
    public string? Property { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }
    public bool? Inserted { get; init; }
    public bool? Changed { get; init; }
    public bool? DryRun { get; init; }
    public bool? Succeeded { get; init; }
    public bool? Reverted { get; init; }
    public System.Text.Json.JsonElement? Build { get; init; }
    public string? Note { get; init; }
    public string? Next { get; init; }
}

