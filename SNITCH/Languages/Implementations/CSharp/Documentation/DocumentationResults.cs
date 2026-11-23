namespace Snitch.Languages.CSharp.Documentation;

/// <summary>One answer of the documentation surface: XML docs, the undocumented public API or the project docs.</summary>
public abstract record DocumentationResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

public sealed record DocumentationFailure : DocumentationResult;

public sealed record XmlDocParam(string? Name, string? Text);

public sealed record XmlDocException(string? Cref, string? Text);

public sealed record XmlDocParsed
{
    public string? Summary { get; init; }
    public string? Returns { get; init; }
    public string? Remarks { get; init; }
    public List<XmlDocParam>? Params { get; init; }
    public List<XmlDocParam>? TypeParams { get; init; }
    public List<XmlDocException>? Exceptions { get; init; }
    public List<string?>? SeeAlso { get; init; }

    /// <summary>The raw XML, when it could not be parsed: the caller still gets what the symbol carries.</summary>
    public string? Raw { get; init; }
}

public sealed record XmlDocSymbolRow(
    string Symbol, string Kind, bool HasDocs, string? RawXml, XmlDocParsed? Parsed);

public sealed record GetXmlDocsResult : DocumentationResult
{
    public string? SymbolName { get; init; }
    public int? MatchCount { get; init; }
    public List<XmlDocSymbolRow>? Results { get; init; }
}

public sealed record UndocumentedSymbolRow(
    string Symbol, string Kind, string Accessibility, string Project, string? FilePath, int? Line);

public sealed record FindUndocumentedResult : DocumentationResult
{
    public string? ProjectFilter { get; init; }
    public bool? IncludeProtected { get; init; }
    public int? UndocumentedCount { get; init; }
    public Dictionary<string, int>? ByKind { get; init; }
    public List<UndocumentedSymbolRow>? Undocumented { get; init; }
}

public sealed record ProjectDocRow(
    string RelativePath, long SizeBytes, bool? ContentOmitted, string? Content);

public sealed record ReadProjectDocsResult : DocumentationResult
{
    public string? Root { get; init; }
    public int? FileCount { get; init; }
    public int? TotalDocFiles { get; init; }
    public bool? ContentBudgetExhausted { get; init; }
    public List<ProjectDocRow>? Files { get; init; }
}
