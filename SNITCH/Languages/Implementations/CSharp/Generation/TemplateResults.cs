namespace Snitch.Languages.CSharp.Generation;

/// <summary>One answer of the template family: the catalogue, an expansion, a new file, or the store.</summary>
public abstract record TemplateResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

/// <summary>
/// A refusal: the unknown shortcut with the names that do exist, the unreadable store with its schema,
/// the compiler gate with the errors it counted.
/// </summary>
public sealed record TemplateFailure : TemplateResult
{
    public List<string>? Live { get; init; }
    public List<string>? Postfix { get; init; }
    public List<string>? File { get; init; }
    public List<string>? Candidates { get; init; }
    public List<string>? Actions { get; init; }
    public List<string>? Errors { get; init; }
    public string? Schema { get; init; }
    public int? Before { get; init; }
    public int? After { get; init; }
    public int? Added { get; init; }
}

public sealed record TemplateSummaryRow(
    string Name,
    string Kind,
    string Description,
    IReadOnlyDictionary<string, string> Defaults,
    bool Custom);

public sealed record TemplateListResult : TemplateResult
{
    public List<TemplateSummaryRow>? Live { get; init; }
    public List<TemplateSummaryRow>? Postfix { get; init; }
    public List<TemplateSummaryRow>? File { get; init; }
    public int? CustomCount { get; init; }
    public string? Store { get; init; }
    public bool? StoreExists { get; init; }
    public List<string>? Errors { get; init; }
    public string? Usage { get; init; }
}

public sealed record TemplateCompilerSummary(int Before, int After);

public sealed record TemplateExpandResult : TemplateResult
{
    public string? Tool { get; init; }
    public string? Action { get; init; }
    public string? Template { get; init; }
    public string? Kind { get; init; }
    public string? Mode { get; init; }
    public string? File { get; init; }
    public int? Line { get; init; }
    public string? Replaced { get; init; }
    public List<string>? Unresolved { get; init; }
    public TemplateCompilerSummary? CompilerErrors { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public string? Preview { get; init; }
}

public sealed record TemplateCreateResult : TemplateResult
{
    public string? Tool { get; init; }
    public string? Action { get; init; }
    public string? Template { get; init; }
    public string? Type { get; init; }
    public string? Namespace { get; init; }
    public string? File { get; init; }
    public List<string>? Unresolved { get; init; }
    public TemplateCompilerSummary? CompilerErrors { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public string? Preview { get; init; }
}

public sealed record TemplateSaveResult : TemplateResult
{
    public string? Tool { get; init; }
    public string? Action { get; init; }
    public string? Template { get; init; }
    public string? Kind { get; init; }
    public string? Store { get; init; }
    public int? Templates { get; init; }
    public List<string>? Errors { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
}

public sealed record TemplateDeleteResult : TemplateResult
{
    public string? Tool { get; init; }
    public string? Action { get; init; }
    public string? Removed { get; init; }
    public string? Kind { get; init; }
    public string? Store { get; init; }
    public int? Templates { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
}
