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

/// <summary>Why a project could not be located: the message and the names the solution holds.</summary>
public sealed record ProjectLocationFailure
{
    public string? Error { get; init; }
    public IEnumerable<string>? KnownProjects { get; init; }
}

/// <summary>One launchSettings.json profile with the values the app is launched with.</summary>
public sealed record LaunchProfile(
    string Name, string? CommandName, string? ApplicationUrl, string? CommandLineArgs, string? WorkingDirectory,
    bool? LaunchBrowser, Dictionary<string, string>? EnvironmentVariables);

/// <summary>The typed results of the launchSettings.json tool.</summary>
public abstract record LaunchSettingResult
{
    public string? Error { get; init; }
    public IEnumerable<string>? KnownProfiles { get; init; }
    public string? Path { get; init; }
}

public sealed record LaunchSettingFailure : LaunchSettingResult;

public sealed record LaunchSettingsListResult : LaunchSettingResult
{
    public bool? Exists { get; init; }
    public List<LaunchProfile>? Profiles { get; init; }
    public LaunchProfile? Profile { get; init; }
    public string? Note { get; init; }
}

public sealed record LaunchSettingsSetResult : LaunchSettingResult
{
    public LaunchProfile? Profile { get; init; }
    public bool? Created { get; init; }
    public bool? FileCreated { get; init; }
    public bool? DryRun { get; init; }
    public string? Preview { get; init; }
    public bool? Succeeded { get; init; }
    public string? Note { get; init; }
}

public sealed record LaunchSettingsRemoveResult : LaunchSettingResult
{
    public string? ProfileName { get; init; }
    public bool? Removed { get; init; }
    public bool? DryRun { get; init; }
    public bool? ConfirmRequired { get; init; }
    public List<string>? Remaining { get; init; }
    public string? Note { get; init; }
}

/// <summary>One .pubxml with the MSBuild properties it sets.</summary>
public sealed record PublishProfileEntry(
    string Name, string File, DateTime? LastModified, Dictionary<string, string> Properties);

public sealed record ProfilePropertyChange(string Property, string? From, string? To);

public sealed record ProfilePropertyRefusal(string Property, string? Reason);

/// <summary>The typed results of the publish-profile tool.</summary>
public abstract record PublishProfileResult
{
    public string? Error { get; init; }
    public IEnumerable<string>? KnownProfiles { get; init; }
    public string? Path { get; init; }
}

public sealed record PublishProfileFailure : PublishProfileResult;

public sealed record PublishProfileListResult : PublishProfileResult
{
    public string? ProfilesDirectory { get; init; }
    public bool? Exists { get; init; }
    public List<PublishProfileEntry>? Profiles { get; init; }
    public PublishProfileEntry? Profile { get; init; }
    public string? Note { get; init; }
}

public sealed record PublishProfileSetResult : PublishProfileResult
{
    public string? Name { get; init; }
    public bool? CreatedFile { get; init; }
    public bool? Changed { get; init; }
    public List<ProfilePropertyChange>? Changes { get; init; }
    public List<ProfilePropertyRefusal>? Refused { get; init; }
    public bool? DryRun { get; init; }
    public bool? Succeeded { get; init; }
    public string? Note { get; init; }
    public string? Next { get; init; }
}

public sealed record PublishProfileDeleteResult : PublishProfileResult
{
    public string? Name { get; init; }
    public bool? Removed { get; init; }
    public bool? ConfirmRequired { get; init; }
    public string? Note { get; init; }
}

/// <summary>
/// One packaging command's outcome — publish, pack, project reference or nuget push: what ran, where,
/// how it ended and the truncated streams. A refusal is the record with only <see cref="Error"/> set.
/// </summary>
public sealed record BuildPackagingResult
{
    public string? Error { get; init; }
    public IEnumerable<string>? Candidates { get; init; }
    public string? Action { get; init; }
    public string? Project { get; init; }
    public string? Reference { get; init; }
    public string? Package { get; init; }
    public string? Source { get; init; }
    public string? ApiKey { get; init; }
    public string? Command { get; init; }
    public string? WorkingDirectory { get; init; }
    public bool? TimedOut { get; init; }
    public int? ExitCode { get; init; }
    public bool? Succeeded { get; init; }
    public long? DurationMs { get; init; }
    public string? Stdout { get; init; }
    public string? Stderr { get; init; }
    public string? Note { get; init; }
}

/// <summary>One compiler diagnostic parsed out of a build's output.</summary>
public sealed record BuildProjectDiagnostic(
    string File, int? Line, int? Column, string Code, string Message, string? Project)
{
    /// <summary>The offending source line, trimmed, when <see cref="File"/> and <see cref="Line"/> exist on disk.</summary>
    public string? SourceLine { get; init; }

    /// <summary>One line before and after the offending line, numbered (<c>  41: text</c>), when the file exists.</summary>
    public IReadOnlyList<string>? SourceContext { get; init; }
}

/// <summary>A build's structured answer: the diagnostics, the counts and the analyzer pass.</summary>
public sealed record BuildProjectResult
{
    public string? Error { get; init; }
    public string? Command { get; init; }
    public bool? Succeeded { get; init; }
    public int? ExitCode { get; init; }
    public int? ErrorCount { get; init; }
    public int? WarningCount { get; init; }
    public string? Configuration { get; init; }
    public bool? NoCopyOutput { get; init; }
    public long? DurationMs { get; init; }
    public List<BuildProjectDiagnostic>? Errors { get; init; }
    public List<BuildProjectDiagnostic>? Warnings { get; init; }
    public System.Text.Json.JsonElement? Analysis { get; init; }
    public string? RawOutput { get; init; }
}

/// <summary>One shell command's outcome.</summary>
public sealed record RunCommandResult
{
    public string? Error { get; init; }
    public string? Shell { get; init; }
    public string? WorkingDirectory { get; init; }
    public bool? TimedOut { get; init; }
    public int? ExitCode { get; init; }
    public long? DurationMs { get; init; }
    public string? Note { get; init; }
    public string? Stdout { get; init; }
    public string? Stderr { get; init; }
}

/// <summary>One Visual Studio installation vswhere reports.</summary>
public sealed record VisualStudioInstall(string? DisplayName, string? Version, string? InstallationPath);

public sealed record VisualStudioInfo(
    string? VswherePath, int? Count, List<VisualStudioInstall>? Installations, string? Note, bool? ParseError,
    string? Raw);

public sealed record DotnetToolchain(string Version, string[] Sdks, string[] Runtimes);

public sealed record MsvcToolchain(string? ClOnPath, List<string> ClInVsInstalls, string? Note);

/// <summary>One path the caller asked about.</summary>
public sealed record EnvironmentPathInfo(
    string Path, bool? Exists, string? Type, long? SizeBytes, double? SizeMb, string? LastModified, string? Error);

/// <summary>The local toolchain report.</summary>
public sealed record EnvironmentInfoResult
{
    public string? Error { get; init; }
    public string? Os { get; init; }
    public string? OsArchitecture { get; init; }
    public string? ProcessArchitecture { get; init; }
    public string? WorkingDirectory { get; init; }
    public DotnetToolchain? Dotnet { get; init; }
    public VisualStudioInfo? VisualStudio { get; init; }
    public MsvcToolchain? Msvc { get; init; }
    public List<EnvironmentPathInfo>? Paths { get; init; }
}

/// <summary>The error and warning lines a build log holds.</summary>
public sealed record BuildLogErrorsResult
{
    public string? Error { get; init; }
    public string? LogPath { get; init; }
    public string? Encoding { get; init; }
    public int? ErrorCount { get; init; }
    public int? WarningCount { get; init; }
    public List<string>? Errors { get; init; }
    public List<string>? Warnings { get; init; }
}

/// <summary>One process the stop_server scan found.</summary>
public sealed record StopServerProcessRow(int Pid, bool? IsSelf, string? Action, string? CommandLine);

/// <summary>What stop_server did to the running instances.</summary>
public sealed record StopServerResult
{
    public int? SelfPid { get; init; }
    public int? InstancesFound { get; init; }
    public int? StoppedOthers { get; init; }
    public bool? SelfWillExit { get; init; }
    public string? Note { get; init; }
    public List<StopServerProcessRow>? Results { get; init; }
}




