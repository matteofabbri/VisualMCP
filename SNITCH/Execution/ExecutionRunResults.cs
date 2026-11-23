namespace Snitch.Execution;

/// <summary>
/// The typed results of the EF Core migration workflow: a command outcome for the actions that run
/// <c>dotnet ef</c>, and the field-level drift report <c>model-diff</c> produces without it.
/// </summary>
public abstract record EfMigrationResult
{
    public string? Error { get; init; }
    public IEnumerable<string>? Candidates { get; init; }
}

/// <summary>A refusal that belongs to no single action (an unknown action, a missing argument).</summary>
public sealed record EfMigrationFailure : EfMigrationResult;

public sealed record EfMigrationCommandResult : EfMigrationResult
{
    public string? Project { get; init; }
    public string? ProjectPath { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? Action { get; init; }
    public string? Command { get; init; }
    public bool? TimedOut { get; init; }
    public int? ExitCode { get; init; }
    public long? DurationMs { get; init; }
    public bool? Succeeded { get; init; }
    public bool? PendingModelChanges { get; init; }
    public string? Stdout { get; init; }
    public string? Stderr { get; init; }
    public string? Hint { get; init; }
}

public sealed record EfTypeMismatch(string Property, string? Model, string? Snapshot);

public sealed record EfEntityDrift(
    string Type, string? Table, bool Resolved, int PropertiesInModel, int PropertiesInSnapshot,
    List<string> AddedInTheModel, List<string> NotOnTheEntityType, List<EfTypeMismatch> TypeMismatches);

public sealed record EfModelDiffResult : EfMigrationResult
{
    public string? Project { get; init; }
    public string? Snapshot { get; init; }
    public string? SnapshotClass { get; init; }
    public string? DbContext { get; init; }
    public int? EntityCount { get; init; }
    public bool? Drifted { get; init; }
    public List<EfEntityDrift>? Entities { get; init; }
    public List<string>? EntitiesMissingFromSnapshot { get; init; }
    public string? Note { get; init; }
}

/// <summary>What launching a project under <c>dotnet run</c> produced.</summary>
public sealed record RunProjectResult
{
    public string? Error { get; init; }
    public string? ConfigsPath { get; init; }
    public List<string>? KnownConfigs { get; init; }
    public string? Project { get; init; }
    public string? ProjectPath { get; init; }
    public string? Config { get; init; }
    public string? Configuration { get; init; }
    public bool? NoBuild { get; init; }
    public List<string>? Environment { get; init; }
    public string? Command { get; init; }
    public bool? TimedOut { get; init; }
    public int? ExitCode { get; init; }
    public long? DurationMs { get; init; }
    public string? Note { get; init; }
    public string? Stdout { get; init; }
    public string? Stderr { get; init; }
}
