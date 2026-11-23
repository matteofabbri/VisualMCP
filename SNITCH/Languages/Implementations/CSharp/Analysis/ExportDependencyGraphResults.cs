namespace Snitch.Languages.CSharp.Analysis;

/// <summary>The dependency graph as a diagram artifact, or the reason there is none.</summary>
public sealed record DependencyGraphResult
{
    public string? Error { get; init; }
    public string? Tool { get; init; }
    public string? Format { get; init; }
    public string? Level { get; init; }
    public int? NodeCount { get; init; }
    public int? EdgeCount { get; init; }
    public int? TypeNodesFound { get; init; }
    public bool? Truncated { get; init; }
    public string? Graph { get; init; }
}
