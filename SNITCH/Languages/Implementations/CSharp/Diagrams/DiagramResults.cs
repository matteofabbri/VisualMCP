namespace Snitch.Languages.CSharp.Diagrams;

/// <summary>What a diagram operation reports: the text, or the reason there is none.</summary>
public abstract record DiagramResult
{
    public string? Error { get; init; }
}

/// <summary>The call graph as a Mermaid flowchart or Graphviz DOT.</summary>
public sealed record CallGraphResult : DiagramResult
{
    public string? Tool { get; init; }
    public string? Entry { get; init; }
    public string? Direction { get; init; }
    public int? Depth { get; init; }
    public string? Format { get; init; }
    public int? NodeCount { get; init; }
    public int? EdgeCount { get; init; }
    public bool? Truncated { get; init; }
    public string? Graph { get; init; }
}

/// <summary>The static call order of one method as a Mermaid sequence diagram.</summary>
public sealed record SequenceDiagramResult : DiagramResult
{
    public string? Tool { get; init; }
    public string? Entry { get; init; }
    public int? Depth { get; init; }
    public int? MessageCount { get; init; }
    public bool? Truncated { get; init; }
    public List<string>? Participants { get; init; }
    public string? Graph { get; init; }
    public string? Note { get; init; }
}
