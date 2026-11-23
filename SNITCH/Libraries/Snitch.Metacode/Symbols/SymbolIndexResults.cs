namespace Snitch.Metacode.Symbols;

/// <summary>
/// One answer of the symbol index. Every operation carries the same failure shape, and the database it
/// read, so a caller never has to guess whether a member is present.
/// </summary>
public abstract record SymbolIndexResult
{
    public string? Error { get; init; }
    public string? Database { get; init; }
    public string? Query { get; init; }
    public string? Note { get; init; }
}

/// <summary>A refusal: no index, no such symbol, or an action that needs an argument.</summary>
public sealed record SymbolIndexFailure : SymbolIndexResult;

public sealed record SymbolIndexBuildResult : SymbolIndexResult
{
    public List<string>? Projects { get; init; }
    public int? Scanned { get; init; }
    public int? Indexed { get; init; }
    public int? Skipped { get; init; }
    public int? Unsupported { get; init; }
    public int? Pruned { get; init; }
    public int? Failed { get; init; }
    public List<string>? Failures { get; init; }
    public int? Declarations { get; init; }
    public int? Usages { get; init; }
    public int? Documents { get; init; }
    public long? Milliseconds { get; init; }
}

public sealed record SymbolKindRow(string Kind, int Count);

public sealed record SymbolIndexStatusResult : SymbolIndexResult
{
    public int? Documents { get; init; }
    public int? Symbols { get; init; }
    public int? Declarations { get; init; }
    public int? Usages { get; init; }
    public List<SymbolKindRow>? DeclarationKinds { get; init; }
    public List<SymbolKindRow>? UsageKinds { get; init; }
    public string? Newest { get; init; }
}

public sealed record SymbolMatchRow(
    string Key,
    string Name,
    string Display,
    string Kind,
    string Signature,
    string Accessibility,
    string Modifiers,
    string? Summary,
    string Container,
    string Project,
    string File,
    int Line,
    int Column,
    int Uses);

public sealed record SymbolFindResult : SymbolIndexResult
{
    public bool? Partial { get; init; }
    public string? Kind { get; init; }
    public int? Count { get; init; }
    public List<SymbolMatchRow>? Matches { get; init; }
}

public sealed record SymbolLocationRow(
    string File, int Line, int Column, int Start, int Length, int EndLine, int EndColumn, string Project);

/// <summary>
/// One member that uses a symbol. Declared and Column are null when the row comes from
/// describe (its caller list is the shorter shape); the serializer drops them.
/// </summary>
public sealed record SymbolCallerRow(
    string? Container,
    string Key,
    string? Kind,
    bool? Declared,
    string? File,
    int? Line,
    int? Column,
    int Uses,
    List<string> Kinds);

public sealed record SymbolDetailRow(
    string Key,
    string Name,
    string Display,
    string Kind,
    string Signature,
    string Accessibility,
    string Modifiers,
    string? Summary,
    string Container,
    string Namespace,
    string Project,
    bool IsStatic,
    bool IsAbstract,
    bool IsVirtual,
    bool IsOverride,
    bool IsExtension,
    List<SymbolLocationRow> Declarations,
    List<SymbolKindRow> Uses,
    List<SymbolCallerRow> Callers);

public sealed record SymbolDescribeResult : SymbolIndexResult
{
    public int? Count { get; init; }
    public List<SymbolDetailRow>? Symbols { get; init; }
}

public sealed record SymbolReferenceRow(
    string Kind,
    string Symbol,
    string Key,
    string? Container,
    string ContainerKey,
    string File,
    int Line,
    int Column,
    int Start,
    int Length,
    string? Snippet);

public sealed record SymbolReferencesResult : SymbolIndexResult
{
    public List<string>? Keys { get; init; }
    public int? Count { get; init; }
    public List<SymbolKindRow>? ByKind { get; init; }
    public List<SymbolReferenceRow>? References { get; init; }
}

public sealed record SymbolCallersResult : SymbolIndexResult
{
    public int? Count { get; init; }
    public List<SymbolCallerRow>? Callers { get; init; }
}

public sealed record SymbolCalleeRow(
    string? Symbol,
    string Name,
    string Key,
    string? Kind,
    bool Declared,
    string? File,
    int? Line,
    int Uses,
    List<string> Kinds);

public sealed record SymbolCalleesResult : SymbolIndexResult
{
    public int? Count { get; init; }
    public List<SymbolCalleeRow>? Callees { get; init; }
}

public sealed record SymbolEdgeRow(string Key, string Name, string? Kind, bool Declared, string? File, int? Line);

public sealed record SymbolHierarchyRow(
    string Key,
    string Name,
    string Kind,
    string Display,
    string? File,
    int? Line,
    List<SymbolEdgeRow> Extends,
    List<SymbolEdgeRow> Implements,
    List<SymbolEdgeRow> ExtendedBy,
    List<SymbolEdgeRow> ImplementedBy,
    List<SymbolEdgeRow> Overrides,
    List<SymbolEdgeRow> OverriddenBy);

public sealed record SymbolHierarchyResult : SymbolIndexResult
{
    public int? Count { get; init; }
    public List<SymbolHierarchyRow>? Symbols { get; init; }
}

public sealed record SymbolMemberRow(
    string Name,
    string Kind,
    string Signature,
    string Accessibility,
    string Modifiers,
    string? Summary,
    int Line,
    int Column);

public sealed record SymbolOutlineResult : SymbolIndexResult
{
    public string? Symbol { get; init; }
    public string? Path { get; init; }
    public int? Count { get; init; }
    public List<SymbolMemberRow>? Members { get; init; }
}

public sealed record SymbolTreeRow(string Key, string Name, string Kind, string? File, int? Line, string Text);

public sealed record SymbolMetacodeResult : SymbolIndexResult
{
    public string? Path { get; init; }
    public int? Count { get; init; }
    public List<SymbolTreeRow>? Trees { get; init; }
}

public sealed record SymbolUnusedRow(
    string Name, string Kind, string Signature, string Accessibility, string Container, string? File, int? Line);

public sealed record SymbolUnusedResult : SymbolIndexResult
{
    public int? Count { get; init; }
    public List<SymbolUnusedRow>? Declarations { get; init; }
}
