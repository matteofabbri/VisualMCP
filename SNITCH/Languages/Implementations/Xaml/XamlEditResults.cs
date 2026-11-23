namespace Snitch.Languages.Xaml;

/// <summary>One answer of the XAML editing side: a rename plan, an extract, a promotion or a format.</summary>
public abstract record XamlEditResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
    public string? History { get; init; }
    public string? Diff { get; init; }
}

/// <summary>
/// A refusal. The lists are the ones that make the refusal actionable — the names a file declares,
/// the elements that start on a line, the tags the scanner found, the attributes an element carries.
/// </summary>
public sealed record XamlEditFailure : XamlEditResult
{
    public List<string>? Names { get; init; }
    public List<string>? Keys { get; init; }
    public List<XamlCandidateRow>? Elements { get; init; }
    public List<XamlTagRow>? Tags { get; init; }
    public List<string>? Attributes { get; init; }
    public List<string>? Known { get; init; }
    public string? Hint { get; init; }
    public string? Element { get; init; }
    public int? Line { get; init; }
    public int? Column { get; init; }
    public string? Preview { get; init; }
}

public sealed record XamlCandidateRow(int Line, string? Element);

public sealed record XamlTagRow(string? Name, int Start, int End);

public sealed record XamlFileChange(string File, int Replacements, string LineDiff);

public sealed record XamlRenameResult : XamlEditResult
{
    public string? File { get; init; }
    public string? Kind { get; init; }
    public string? OldName { get; init; }
    public string? NewName { get; init; }
    public bool? Changed { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public int? FilesChanged { get; init; }
    public List<XamlFileChange>? Files { get; init; }
    public List<string>? Skipped { get; init; }
    public List<string>? Notes { get; init; }
}

public sealed record XamlSetterRow(string Property, string Value);

public sealed record XamlExtractDetails
{
    public string? Element { get; init; }
    public int? Line { get; init; }
    public string? Key { get; init; }
    public string? TargetType { get; init; }
    public List<XamlSetterRow>? Setters { get; init; }
    public string? Resources { get; init; }
}

public sealed record XamlExtractStyleResult : XamlEditResult
{
    public string? File { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public bool? Changed { get; init; }
    public XamlExtractDetails? Details { get; init; }
}

public sealed record XamlPromoteDetails
{
    public string? Element { get; init; }
    public int? Line { get; init; }
    public string? Attribute { get; init; }
    public string? Literal { get; init; }
    public string? Key { get; init; }
    public string? Kind { get; init; }
    public string? Dialect { get; init; }
    public string? Resource { get; init; }
    public string? Reference { get; init; }
    public List<string>? NamespacesAdded { get; init; }
    public string? Resources { get; init; }
}

public sealed record XamlPromoteResult : XamlEditResult
{
    public string? File { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public bool? Changed { get; init; }
    public XamlPromoteDetails? Details { get; init; }
}

public sealed record XamlFormatDetails
{
    public string? Indent { get; init; }
    public int? LinesChanged { get; init; }
}

public sealed record XamlFormatResult : XamlEditResult
{
    public string? File { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public bool? Changed { get; init; }
    public XamlFormatDetails? Details { get; init; }
}
