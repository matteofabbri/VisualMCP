namespace Snitch.Languages.CSharp.Navigation;

/// <summary>
/// The typed results of the navigation service. Every member nullable; a refusal is the record with
/// only <see cref="Error"/> set.
/// </summary>
public abstract record NavigationResult
{
    public string? Error { get; init; }
}

public sealed record NavigationFailure : NavigationResult;

public sealed record NavigationSymbolRow(
    string Name, string Kind, string? ContainingType, string? ContainingNamespace, string? FullyQualifiedName,
    string? File, int? Line, bool Generated, string MatchKind);

public sealed record FindSymbolResult : NavigationResult
{
    public string? SymbolName { get; init; }
    public bool? PartialMatch { get; init; }
    public bool? CamelHumps { get; init; }
    public bool? FuzzyFallback { get; init; }
    public int? MatchCount { get; init; }
    public List<NavigationSymbolRow>? Matches { get; init; }
    public string? Hint { get; init; }
}

public sealed record ReferenceLocation(string? FilePath, int Line, int Column);

public sealed record ReferenceGroup(
    string Symbol, string Kind, int RefCount, List<ReferenceLocation> References);

public sealed record FindReferencesResult : NavigationResult
{
    public string? SymbolName { get; init; }
    public int? SymbolsFound { get; init; }
    public List<ReferenceGroup>? Results { get; init; }
}

public sealed record InterfaceMemberImplementation(
    string? InterfaceMember, string? ImplementingMember, string? File, int? Line, bool IsExplicit);

public sealed record InterfaceImplementor(
    string Name, string Kind, string? File, int? Line, List<InterfaceMemberImplementation> MemberImplementations);

public sealed record InterfaceImplementationRow(
    string Interface, string? File, int MemberCount, int ImplementorCount, List<InterfaceImplementor> Implementors);

public sealed record FindImplementationsResult : NavigationResult
{
    public string? InterfaceName { get; init; }
    public int? MatchedInterfaces { get; init; }
    public List<InterfaceImplementationRow>? Results { get; init; }
}

public sealed record CallSite(string? FilePath, int Line);

public sealed record CallerRow(
    string Caller, string CallerKind, string? File, int? Line, List<CallSite> CallSites);

public sealed record CallerGroup(string Symbol, string Kind, int CallerCount, List<CallerRow> Callers);

public sealed record FindCallersResult : NavigationResult
{
    public string? SymbolName { get; init; }
    public int? MatchCount { get; init; }
    public List<CallerGroup>? Results { get; init; }
}

public sealed record DerivedTypeRow(
    string Name, string Kind, string Accessibility, bool IsAbstract, bool IsSealed, string? File, int? Line);

public sealed record DerivedTypesRow(
    string BaseType, string Kind, int DerivedCount, bool Transitive, List<DerivedTypeRow> DerivedTypes);

public sealed record FindDerivedTypesResult : NavigationResult
{
    public string? TypeName { get; init; }
    public int? MatchCount { get; init; }
    public List<DerivedTypesRow>? Results { get; init; }
}

public sealed record TypeMemberRow(
    string Name, string Kind, string? Signature, string Accessibility, bool IsStatic, bool IsAbstract, bool IsOverride,
    bool IsVirtual, string? XmlDoc, string? File, int? Line);

public sealed record TypeMembersRow(
    string Type, string Kind, string Accessibility, string? BaseType, List<string> Interfaces, string? XmlDoc,
    string? File, int? Line, int MemberCount, List<TypeMemberRow> Members);

public sealed record GetTypeMembersResult : NavigationResult
{
    public string? TypeName { get; init; }
    public int? MatchCount { get; init; }
    public List<TypeMembersRow>? Results { get; init; }
}

public sealed record SymbolLocation(string? FilePath, int Line);

public sealed record SymbolInfoResult : NavigationResult
{
    public string? FilePath { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
    public string? TokenText { get; init; }
    public string? Info { get; init; }
    public string? Symbol { get; init; }
    public string? Kind { get; init; }
    public string? ContainingType { get; init; }
    public string? ContainingNs { get; init; }
    public string? Accessibility { get; init; }
    public bool? IsStatic { get; init; }
    public string? InferredType { get; init; }
    public string? XmlDoc { get; init; }
    public SymbolLocation? DefinedAt { get; init; }
}
