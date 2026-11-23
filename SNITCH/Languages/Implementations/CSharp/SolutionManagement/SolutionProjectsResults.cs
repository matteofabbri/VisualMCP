namespace Snitch.Languages.CSharp.SolutionManagement;

/// <summary>What a solution-project operation reports: the projects now in the solution, or the reason it failed.</summary>
public sealed record SolutionProjectsResult
{
    public string? Error { get; init; }
    public string? Solution { get; init; }
    public List<string>? Added { get; init; }
    public List<string>? Removed { get; init; }
    public int? ProjectCount { get; init; }
    public List<string>? Projects { get; init; }
    public string? Output { get; init; }
    public string? Command { get; init; }
}
