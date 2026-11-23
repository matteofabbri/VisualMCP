namespace Snitch.Languages.Yaml;

/// <summary>What a YAML operation reports: the outcome, or the reason there is none.</summary>
public abstract record YamlResult
{
    /// <summary>The refusal, when the request could not be served.</summary>
    public string? Error { get; init; }

    /// <summary>What the numbers mean, when a note adds something the fields do not say.</summary>
    public string? Note { get; init; }
}

/// <summary>A refused YAML request, with the rule catalogue when an unknown rule was named.</summary>
public sealed record YamlFailure : YamlResult
{
    /// <summary>The rules the scanner knows, when the request named one it does not.</summary>
    public List<YamlRuleRow>? Rules { get; init; }
}

/// <summary>One rule of the catalogue: its id and what a finding proves.</summary>
public sealed record YamlRuleRow(string Id, string Proves);

/// <summary>What one scanned YAML file holds, including a manifest's identity.</summary>
public sealed record YamlFileRow(
    string File, int Lines, int Documents, List<string> Keys, string? Kind, string? ApiVersion, string? Name,
    int Findings);

/// <summary>What the YAML files are: documents, top-level keys and the manifest identity.</summary>
public sealed record YamlInventoryResult : YamlResult
{
    public string? Root { get; init; }
    public int? FileCount { get; init; }
    public bool? Truncated { get; init; }
    public int? MaxFiles { get; init; }
    public int? TotalFindings { get; init; }
    public List<YamlFileRow>? Files { get; init; }
    public string? Hint { get; init; }
}

/// <summary>The findings, split by severity.</summary>
public sealed record YamlSeverityCounts(int Error, int Warning, int Info);

/// <summary>The findings of the rule set, filtered by severity and rule id.</summary>
public sealed record YamlAnalyzeResult : YamlResult
{
    public string? Root { get; init; }
    public int? FilesAnalyzed { get; init; }
    public bool? FilesTruncated { get; init; }
    public string? MinSeverity { get; init; }
    public string? Rule { get; init; }
    public int? FindingCount { get; init; }
    public YamlSeverityCounts? Counts { get; init; }
    public Dictionary<string, int>? ByRule { get; init; }
    public List<YamlFinding>? Findings { get; init; }
    public bool? Truncated { get; init; }
}
