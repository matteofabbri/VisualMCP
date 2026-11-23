namespace Snitch.Languages.CSharp.Packages;

/// <summary>One answer of the NuGet family: what is installed, what is outdated, what is vulnerable, where a package is.</summary>
public abstract record NuGetResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

/// <summary>A refusal: no solution, no such project, a CLI that timed out or failed.</summary>
public sealed record NuGetFailure : NuGetResult
{
    public int? ExitCode { get; init; }
    public string? Output { get; init; }
    public string? Command { get; init; }
}

public sealed record NuGetVulnerability(string? Severity, string? AdvisoryUrl);

public sealed record NuGetVersionGroup(string? Version, List<string>? Projects);

public sealed record NuGetConflict(string Id, List<NuGetVersionGroup> Versions);

public sealed record NuGetPackageRow(
    string Project, string Framework, string Id, string? Requested, string? Resolved, bool Transitive);

public sealed record NuGetListResult : NuGetResult
{
    public string? Target { get; init; }
    public string? ProjectFilter { get; init; }
    public int? PackageCount { get; init; }
    public int? ConflictCount { get; init; }
    public List<NuGetConflict>? Conflicts { get; init; }
    public List<NuGetPackageRow>? Packages { get; init; }
}

public sealed record NuGetUpdateRow(
    string Id, string Project, string Framework, string? Resolved, string? Latest, bool Transitive);

public sealed record NuGetUpdatesResult : NuGetResult
{
    public string? Target { get; init; }
    public string? ProjectFilter { get; init; }
    public bool? IncludePrerelease { get; init; }
    public int? OutdatedCount { get; init; }
    public List<NuGetUpdateRow>? Updates { get; init; }
}

public sealed record NuGetVulnerableRow(
    string Id,
    string Project,
    string Framework,
    string? Resolved,
    bool Transitive,
    List<NuGetVulnerability> Vulnerabilities);

public sealed record NuGetVulnerabilitiesResult : NuGetResult
{
    public string? Target { get; init; }
    public string? ProjectFilter { get; init; }
    public bool? IncludeTransitive { get; init; }
    public int? VulnerablePackageCount { get; init; }
    public int? AdvisoryCount { get; init; }
    public Dictionary<string, int>? BySeverity { get; init; }
    public List<NuGetVulnerableRow>? Vulnerabilities { get; init; }
}

public sealed record NuGetLibFramework(string Framework, List<string> Dlls);

public sealed record NuGetLocateResult : NuGetResult
{
    public string? PackageId { get; init; }
    public string? NugetRoot { get; init; }
    public string? CacheDir { get; init; }
    public string? RequestedVersion { get; init; }
    public string? Message { get; init; }
    public List<string>? AvailableVersions { get; init; }
    public bool? Found { get; init; }
    public int? VersionCount { get; init; }
    public List<string>? Versions { get; init; }
    public string? Version { get; init; }
    public string? Path { get; init; }
    public int? LibFrameworkCount { get; init; }
    public List<NuGetLibFramework>? LibFrameworks { get; init; }
    public int? DllCount { get; init; }
    public List<string>? Dlls { get; init; }
}

public sealed record NuGetAddResult : NuGetResult
{
    public string? Project { get; init; }
    public string? Csproj { get; init; }
    public string? PackageId { get; init; }
    public string? Version { get; init; }
    public bool? Prerelease { get; init; }
    public bool? Succeeded { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
}

public sealed record NuGetRemoveResult : NuGetResult
{
    public string? Project { get; init; }
    public string? PackageId { get; init; }
    public bool? Removed { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
}

public sealed record NuGetFixedRow(string Id, string Project, string? From, string Action);

public sealed record NuGetManualRow(string Id, string Project, string? Resolved, string Reason);

public sealed record NuGetFixResult : NuGetResult
{
    public string? Target { get; init; }
    public int? VulnerableFound { get; init; }
    public int? FixedCount { get; init; }
    public List<NuGetFixedRow>? Updated { get; init; }
    public List<NuGetManualRow>? NeedsManualAttention { get; init; }
}

public sealed record NuGetUnifyRow(string Project, string Action);

public sealed record NuGetUnifyResult : NuGetResult
{
    public string? PackageId { get; init; }
    public string? Version { get; init; }
    public int? ProjectsUpdated { get; init; }
    public List<NuGetUnifyRow>? Results { get; init; }
}
