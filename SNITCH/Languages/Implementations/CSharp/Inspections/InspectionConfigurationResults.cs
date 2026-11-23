namespace Snitch.Languages.CSharp.Inspections;

/// <summary>One answer of the inspection administration: a severity, a suppression or any other editorconfig option.</summary>
public abstract record InspectionConfigurationResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

/// <summary>A refusal: not a diagnostic id, not a severity, not an option this tool authors.</summary>
public sealed record InspectionConfigurationFailure : InspectionConfigurationResult
{
    public List<string>? Examples { get; init; }
}

public sealed record InspectionCompilerSummary(int Before, int After);

public sealed record DiagnosticSeverityResult : InspectionConfigurationResult
{
    public bool? Configured { get; init; }
    public string? Id { get; init; }
    public string? Severity { get; init; }
    public string? Scope { get; init; }
    public string? EditorConfig { get; init; }
    public string? Section { get; init; }
    public string? Key { get; init; }
    public string? Previous { get; init; }
    public int? Line { get; init; }
    public bool? Changed { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
}

public sealed record SuppressionResult : InspectionConfigurationResult
{
    public bool? Suppressed { get; init; }
    public string? Id { get; init; }
    public string? Strategy { get; init; }
    public string? Symbol { get; init; }
    public string? File { get; init; }
    public int? FromLine { get; init; }
    public int? ToLine { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public InspectionCompilerSummary? CompilerErrors { get; init; }
    public bool? Refused { get; init; }
    public int? Before { get; init; }
    public int? After { get; init; }
    public int? Added { get; init; }
    public List<string>? Errors { get; init; }
}

public sealed record EditorConfigOptionResult : InspectionConfigurationResult
{
    public bool? Configured { get; init; }
    public string? Option { get; init; }
    public string? Value { get; init; }
    public string? Scope { get; init; }
    public string? EditorConfig { get; init; }
    public string? Section { get; init; }
    public string? Previous { get; init; }
    public int? Line { get; init; }
    public bool? Changed { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
}
