namespace Snitch.Languages.CSharp.Navigation;

public abstract record ExplorationResult
{
    public string? Error { get; init; }
}

public sealed record ExplorationFailure : ExplorationResult;

public sealed record EndpointRow(
    string Kind, string Verb, string Route, string Method, string? ContainingType, string? File, int? Line);

public sealed record FindEndpointsResult : ExplorationResult
{
    public string? ProjectFilter { get; init; }
    public int? Count { get; init; }
    public bool? Truncated { get; init; }
    public Dictionary<string, int>? ByVerb { get; init; }
    public List<EndpointRow>? Endpoints { get; init; }
    public string? Note { get; init; }
}

public sealed record TodoRow(string Marker, string Text, string? File, int? Line);

public sealed record FindTodosResult : ExplorationResult
{
    public string? ProjectFilter { get; init; }
    public int? Count { get; init; }
    public Dictionary<string, int>? ByMarker { get; init; }
    public List<TodoRow>? Todos { get; init; }
}

public sealed record FileMatchRow(string File, string Name, string MatchKind);

public sealed record FindFileResult : ExplorationResult
{
    public string? Query { get; init; }
    public int? Count { get; init; }
    public List<FileMatchRow>? Files { get; init; }
    public string? Note { get; init; }
}

public sealed record StackFrameRow(string Method, string? File, int? Line, string Raw);

public sealed record AnalyzeStackTraceResult : ExplorationResult
{
    public int? Frames { get; init; }
    public int? Resolved { get; init; }
    public int? Unresolved { get; init; }
    public Dictionary<string, int>? ByFile { get; init; }
    public List<StackFrameRow>? Stack { get; init; }
    public string? Note { get; init; }
}

/// <summary>One node of the call hierarchy: the member, its children and the nested chain in its direction.</summary>
public sealed record CallHierarchyNode(
    string Name, string? Kind, string? File, int? Line, List<CallHierarchyNode>? Children, string? Note)
{
    public int? Count { get; init; }
    public CallHierarchyNode? Callers { get; init; }
    public CallHierarchyNode? Calls { get; init; }
}

public sealed record CallHierarchyResult : ExplorationResult
{
    public string? Symbol { get; init; }
    public string? Kind { get; init; }
    public string? Direction { get; init; }
    public int? Depth { get; init; }
    public CallHierarchyNode? Incoming { get; init; }
    public CallHierarchyNode? Outgoing { get; init; }
    public bool? Truncated { get; init; }
    public string? Note { get; init; }
    public List<string>? Candidates { get; init; }
}

public sealed record SolutionMapProjectRow(
    string Name, string? Language, string? Kind, bool IsTest, string? AssemblyName, string? ProjectFile,
    string? Directory, int Documents, int Types, int ProjectReferences, int MetadataReferences);

public sealed record SolutionMapTypeRow(string Name, int Members);

public sealed record SolutionMapAreaRow(
    string Namespace, int Types, int Members, List<SolutionMapTypeRow> Largest);

public sealed record SolutionMapEntryPointRow(string Kind, string Project, string? File, int? Line);

public sealed record SolutionDocumentRow(string Path, string? Title);

public sealed record SolutionMapResult : ExplorationResult
{
    public string? Solution { get; init; }
    public int? ProjectCount { get; init; }
    public List<SolutionMapProjectRow>? Projects { get; init; }
    public List<SolutionMapAreaRow>? Areas { get; init; }
    public List<SolutionMapEntryPointRow>? EntryPoints { get; init; }
    public List<SolutionDocumentRow>? Docs { get; init; }
    public int? Skipped { get; init; }
    public string? Note { get; init; }
}
