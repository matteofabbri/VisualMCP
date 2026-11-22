namespace Snitch.Git;

/// <summary>
/// The typed results of the git write operations. Same convention as <see cref="GitResult"/>'s reads:
/// one record per operation, every member nullable, the MCP serializer drops nulls so each branch keeps
/// its wire shape, and a refusal is the record with only <see cref="GitResult.Error"/> set.
/// </summary>
public sealed record GitStageResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Command { get; init; }
    public int? StagedCount { get; init; }
    public List<string>? Staged { get; init; }

    public static GitStageResult FromError(string message) => new() { Error = message };
}

public sealed record GitCommitResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Committed { get; init; }
    public bool? Amended { get; init; }
    public string? Hash { get; init; }
    public string? ShortHash { get; init; }
    public string? Branch { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
    public IReadOnlyList<CommitViolation>? Violations { get; init; }
    public IReadOnlyList<string>? Types { get; init; }
    public string? Hint { get; init; }

    public static GitCommitResult FromError(string message) => new() { Error = message };
}

public sealed record GitSquashResult : GitResult
{
    public string? RepoDir { get; init; }
    public int? Squashed { get; init; }
    public bool? BecameRootCommit { get; init; }
    public string? Hash { get; init; }
    public string? ShortHash { get; init; }
    public string? Branch { get; init; }
    public int? RemainingCommits { get; init; }
    public string? Note { get; init; }
    public List<string>? Changes { get; init; }

    public static GitSquashResult FromError(string message) => new() { Error = message };
}

/// <summary>Create, delete, rename and switch all answer with the branch they touched and the result.</summary>
public sealed record GitBranchWriteResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Branch { get; init; }
    public bool? CheckedOut { get; init; }
    public string? CurrentBranch { get; init; }
    public string? StartPoint { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
    public string? Deleted { get; init; }
    public bool? Force { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }
    public string? Current { get; init; }
    public bool? Created { get; init; }
    public string? Hint { get; init; }

    public static GitBranchWriteResult FromError(string message) => new() { Error = message };
}
