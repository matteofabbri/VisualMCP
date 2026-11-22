namespace Snitch.Languages.CSharp.Packages;

/// <summary>
/// The typed results of the NuGet package-source service. Every member nullable; a refusal is the
/// record with only <see cref="Error"/> (plus the command and its output) set.
/// </summary>
public abstract record NuGetSourceResult
{
    public string? Error { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
}

/// <summary>A refusal that belongs to no single operation (an unknown action, a missing argument).</summary>
public sealed record NuGetSourceFailure : NuGetSourceResult;

/// <summary>One configured source with the state the CLI reports for it.</summary>
public sealed record NuGetSourceRow(string Name, bool Enabled, string? Url);

public sealed record NuGetSourcesListResult : NuGetSourceResult
{
    public IReadOnlyList<NuGetSourceRow>? Sources { get; init; }
    public string? Note { get; init; }
}

public sealed record NuGetSourceAddResult : NuGetSourceResult
{
    public string? Name { get; init; }
    public string? Url { get; init; }
    public string? Credentials { get; init; }
    public string? Note { get; init; }
}

public sealed record NuGetSourceUpdateResult : NuGetSourceResult
{
    public string? Name { get; init; }
    public string? Url { get; init; }
    public string? Credentials { get; init; }
}

public sealed record NuGetSourceRemoveResult : NuGetSourceResult
{
    public string? Name { get; init; }
    public bool? Removed { get; init; }
}

public sealed record NuGetSourceToggleResult : NuGetSourceResult
{
    public string? Name { get; init; }
    public bool? Enabled { get; init; }
    public string? Note { get; init; }
}
