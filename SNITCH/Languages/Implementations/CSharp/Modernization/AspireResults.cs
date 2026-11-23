namespace Snitch.Languages.CSharp.Modernization;

/// <summary>One answer of the Aspire surface: the installation status, an install or a scaffolded AppHost.</summary>
public abstract record AspireResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

/// <summary>One external `dotnet` run, as the caller sees it.</summary>
public sealed record DotnetReport(string Command, int ExitCode, bool TimedOut, bool Succeeded, string Output);

/// <summary>
/// One step of an install or scaffold. A wrapped step carries Step and Result; a bare report (an
/// install whose result was appended directly) carries the report fields instead.
/// </summary>
public sealed record AspireStep
{
    public string? Step { get; init; }
    public DotnetReport? Result { get; init; }
    public string? Command { get; init; }
    public int? ExitCode { get; init; }
    public bool? TimedOut { get; init; }
    public bool? Succeeded { get; init; }
    public string? Output { get; init; }
}

public sealed record AspireProjectRow(
    string Name, string? Path, bool IsAppHost, bool IsServiceDefaults, bool IsAspireConsumer);

public sealed record AspireSdkInfo(string Version, string? Target);

public sealed record AspireProbeInfo(DotnetReport Templates, DotnetReport Workload);

public sealed record AspireStatusResult : AspireResult
{
    public string? Action { get; init; }
    public string? Solution { get; init; }
    public AspireSdkInfo? Sdk { get; init; }
    public bool? TemplatesInstalled { get; init; }
    public bool? WorkloadInstalled { get; init; }
    public List<string>? AppHosts { get; init; }
    public List<string>? ServiceDefaults { get; init; }
    public List<string>? AspireProjects { get; init; }
    public List<AspireProjectRow>? Projects { get; init; }
    public string? Next { get; init; }
    public AspireProbeInfo? Probe { get; init; }
}

public sealed record AspireInstallResult : AspireResult
{
    public string? Action { get; init; }
    public bool? AlreadyInstalled { get; init; }
    public bool? TemplatesInstalled { get; init; }
    public string? SdkVersion { get; init; }
    public bool? WorkloadInstalled { get; init; }
    public bool? WorkloadAttempted { get; init; }
    public List<AspireStep>? Steps { get; init; }
}

public sealed record AspireAppHostInfo(string Name, string Path, bool AddedToSolution);

public sealed record AspireServiceDefaultsInfo(string Name, string Path, bool Created);

public sealed record AspireResourceRow(string Project, string Path, string Resource);

public sealed record AspireProgramChange(string File, List<string> Added);

public sealed record AspireBuildReport(bool Succeeded, int ExitCode, string? Output);

public sealed record AspireAddResult : AspireResult
{
    public bool? Succeeded { get; init; }
    public string? Solution { get; init; }
    public bool? AlreadyPresent { get; init; }
    public AspireAppHostInfo? AppHost { get; init; }
    public AspireServiceDefaultsInfo? ServiceDefaults { get; init; }
    public List<AspireResourceRow>? Projects { get; init; }
    public List<AspireProgramChange>? ProgramChanges { get; init; }
    public AspireBuildReport? Build { get; init; }
    public List<AspireStep>? Steps { get; init; }
}

public sealed record AspireFailure : AspireResult
{
    public string? Output { get; init; }
    public string? Hint { get; init; }
    public bool? TemplatesInstalled { get; init; }
    public List<string>? KnownProjects { get; init; }
    public List<string>? Reverted { get; init; }
    public AspireBuildReport? Build { get; init; }
    public List<AspireStep>? Steps { get; init; }
}
