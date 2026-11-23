namespace Snitch.Languages.CSharp.Analysis;

/// <summary>One answer of the package-facts store: a refresh, the package list or the dependency edges.</summary>
public abstract record PackageFactsResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

public sealed record PackageFactsFailure : PackageFactsResult
{
    public List<string>? Projects { get; init; }
}

public sealed record PackageFactsProjectRow(
    string Project, int Frameworks, int Packages, int Direct, int Edges);

public sealed record PackageFactsRefreshResult : PackageFactsResult
{
    public List<PackageFactsProjectRow>? Projects { get; init; }
    public List<string>? Skipped { get; init; }
    public int? Stored { get; init; }
}

public sealed record PackageFactRow(
    string Project, string Id, string Version, bool Direct, List<string> Frameworks);

public sealed record PackageFactsListResult : PackageFactsResult
{
    public int? Count { get; init; }
    public int? Returned { get; init; }
    public List<PackageFactRow>? Packages { get; init; }
}

public sealed record PackageDependencyRow(string Project, string Parent, string Framework, string Child);

public sealed record PackageDependenciesResult : PackageFactsResult
{
    public int? Count { get; init; }
    public List<PackageDependencyRow>? Dependencies { get; init; }
}
