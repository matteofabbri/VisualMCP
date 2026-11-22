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

/// <summary>One conflicted path, as the integration operations report it.</summary>
public sealed record GitUnmergedPath(string Path);

public sealed record GitMergeResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Merged { get; init; }
    public bool? Aborted { get; init; }
    public string? Branch { get; init; }
    public string? Strategy { get; init; }
    public bool? Squashed { get; init; }
    public string? Note { get; init; }
    public string? Command { get; init; }
    public List<GitUnmergedPath>? Conflicts { get; init; }
    public string? Output { get; init; }

    public static GitMergeResult FromError(string message) => new() { Error = message };
}

/// <summary>One step of a rebase plan, as the result echoes it back.</summary>
public sealed record GitRebaseStepRow(int Step, string? Commit, string? Action);

public sealed record GitRebaseResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Rebased { get; init; }
    public string? Action { get; init; }
    public string? Onto { get; init; }
    public string? Branch { get; init; }
    public string? Head { get; init; }
    public int? Steps { get; init; }
    public int? Dropped { get; init; }
    public string? Command { get; init; }
    public List<string>? History { get; init; }
    public List<GitRebaseStepRow>? Plan { get; init; }
    public List<GitUnmergedPath>? Conflicts { get; init; }
    public string? Output { get; init; }
    public string? Note { get; init; }
    public string? Expected { get; init; }
    public int? Step { get; init; }

    public static GitRebaseResult FromError(string message) => new() { Error = message };
}

public sealed record GitCherryPickResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Picked { get; init; }
    public string? Action { get; init; }
    public List<string>? Commits { get; init; }
    public List<GitUnmergedPath>? Conflicts { get; init; }
    public string? Output { get; init; }

    public static GitCherryPickResult FromError(string message) => new() { Error = message };
}

public sealed record GitRevertResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Reverted { get; init; }
    public List<string>? Commits { get; init; }
    public List<GitUnmergedPath>? Conflicts { get; init; }
    public string? Output { get; init; }

    public static GitRevertResult FromError(string message) => new() { Error = message };
}

public sealed record GitResetResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Mode { get; init; }
    public string? Target { get; init; }
    public string? Head { get; init; }
    public string? Output { get; init; }
    public string? Note { get; init; }
    public string? Command { get; init; }

    public static GitResetResult FromError(string message) => new() { Error = message };
}

public sealed record GitStashResult : GitResult
{
    public string? Action { get; init; }
    public string? Command { get; init; }
    public List<string>? Entries { get; init; }
    public string? Output { get; init; }

    public static GitStashResult FromError(string message) => new() { Error = message };
}

/// <summary>One tag of <see cref="GitTagResult"/>.</summary>
public sealed record GitTagEntry(string Name, string Commit, string Date, string Subject);

public sealed record GitTagResult : GitResult
{
    public string? RepoDir { get; init; }
    public int? Count { get; init; }
    public List<GitTagEntry>? Tags { get; init; }
    public string? Action { get; init; }
    public string? Tag { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }

    public static GitTagResult FromError(string message) => new() { Error = message };
}

public sealed record GitRemoteWriteResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Action { get; init; }
    public string? Remote { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }

    public static GitRemoteWriteResult FromError(string message) => new() { Error = message };
}

public sealed record GitSyncResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Succeeded { get; init; }
    public string? Action { get; init; }
    public string? Remote { get; init; }
    public string? Branch { get; init; }
    public bool? Forced { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }

    public static GitSyncResult FromError(string message) => new() { Error = message };
}

public sealed record GitRunResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Command { get; init; }
    public int? ExitCode { get; init; }
    public bool? Succeeded { get; init; }
    public int? ElapsedMs { get; init; }
    public string? Stdout { get; init; }
    public string? Stderr { get; init; }

    public static GitRunResult FromError(string message) => new() { Error = message };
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
