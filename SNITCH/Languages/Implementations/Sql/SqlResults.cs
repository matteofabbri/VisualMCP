namespace Snitch.Languages.Sql;

/// <summary>What a <c>.sql</c> operation reports: the outcome, or the reason there is none.</summary>
public abstract record SqlResult
{
    /// <summary>The refusal, when the request could not be served.</summary>
    public string? Error { get; init; }

    /// <summary>What the numbers mean, when a note adds something the fields do not say.</summary>
    public string? Note { get; init; }
}

/// <summary>A refused <c>.sql</c> request, with the rule catalogue when an unknown rule was named.</summary>
public sealed record SqlFailure : SqlResult
{
    /// <summary>The rules the scanner knows, when the request named one it does not.</summary>
    public List<SqlRuleRow>? Rules { get; init; }
}

/// <summary>One rule of the catalogue: its id and what a finding proves.</summary>
public sealed record SqlRuleRow(string Id, string Proves);

/// <summary>What one scanned file holds.</summary>
public sealed record SqlFileRow(
    string File, int Lines, int Statements, List<string> Verbs, int TableCount, List<string> Tables, int Findings);

/// <summary>What the <c>.sql</c> files are: statements, verbs, tables and finding counts.</summary>
public sealed record SqlInventoryResult : SqlResult
{
    public string? Root { get; init; }
    public int? FileCount { get; init; }
    public bool? Truncated { get; init; }
    public int? MaxFiles { get; init; }
    public int? TotalStatements { get; init; }
    public int? TotalFindings { get; init; }
    public List<SqlFileRow>? Files { get; init; }
    public string? Hint { get; init; }
}

/// <summary>The findings, split by severity.</summary>
public sealed record SqlSeverityCounts(int Error, int Warning, int Info);

/// <summary>The schema the scan carries: the tables and columns the scanned DDL declares.</summary>
public sealed record SqlSchemaSummary(
    bool Enabled, int TableCount, int ColumnCount, List<SqlTableSchema>? Tables, string? Note);

/// <summary>The findings of the rule set, filtered by severity and rule id.</summary>
public sealed record SqlAnalyzeResult : SqlResult
{
    public string? Root { get; init; }
    public int? FilesAnalyzed { get; init; }
    public bool? FilesTruncated { get; init; }
    public string? MinSeverity { get; init; }
    public string? Rule { get; init; }
    public int? FindingCount { get; init; }
    public SqlSeverityCounts? Counts { get; init; }
    public Dictionary<string, int>? ByRule { get; init; }
    public SqlSchemaSummary? Schema { get; init; }
    public List<SqlFinding>? Findings { get; init; }
    public bool? Truncated { get; init; }
}
