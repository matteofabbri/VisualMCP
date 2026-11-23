namespace Snitch.Languages.CSharp.Inspections;

/// <summary>What a custom-inspection operation reports: the outcome, or the reason there is none.</summary>
public abstract record CustomInspectionResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
    public string? Path { get; init; }
    public List<string>? Errors { get; init; }
}

/// <summary>Whether the rule file parses, with the rule counts per kind.</summary>
public sealed record CustomInspectionValidationResult : CustomInspectionResult
{
    public bool? Found { get; init; }
    public int? Rules { get; init; }
    public Dictionary<string, int>? ByKind { get; init; }
}

/// <summary>One finding the declared rules produced.</summary>
public sealed record CustomInspectionFindingRow(
    string Rule, string Severity, string Kind, string Message, string? Project, string? File, int Line, int Column,
    string Snippet);

/// <summary>The rules evaluated over the solution, filtered and bounded.</summary>
public sealed record CustomInspectionRunResult : CustomInspectionResult
{
    public string? ProjectFilter { get; init; }
    public int? RuleCount { get; init; }
    public int? Total { get; init; }
    public Dictionary<string, int>? ByRule { get; init; }
    public List<CustomInspectionFindingRow>? Findings { get; init; }
    public bool? Truncated { get; init; }

    /// <summary>The next step, when there is no rule file to evaluate.</summary>
    public string? Next { get; init; }
}
