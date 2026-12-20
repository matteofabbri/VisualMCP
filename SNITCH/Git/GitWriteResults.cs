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
    /// <summary>True when working changes were staged and folded into the squashed commit.</summary>
    public bool? IncludedWorkingChanges { get; init; }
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

/// <summary>One file's conflict summary, as <c>git_conflicts action=list</c> reports it.</summary>
public sealed record GitConflictFileInfo(
    string Path, bool Binary, bool TooLarge, int LineCount, int Hunks,
    List<GitConflictHunkPreview>? Preview);

public sealed record GitConflictHunkPreview(
    int Index, int StartLine, int EndLine, string? OursLabel, string? TheirsLabel,
    int OursLineCount, int TheirsLineCount, string? OursFirstLine, string? TheirsFirstLine);

/// <summary>One hunk of <c>git_conflicts action=show</c>, with all three sides and the rendered text.</summary>
public sealed record GitConflictHunk(
    int Index, int StartLine, int EndLine, string? OursLabel, string? BaseLabel, string? TheirsLabel,
    int OursLineCount, int BaseLineCount, int TheirsLineCount,
    string Ours, string BaseText, string Theirs, string Text);

/// <summary>The merge editor as data: list, show and resolve share the base and add their own members.</summary>
public record GitConflictsResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Operation { get; init; }
    public string? Path { get; init; }
    public string? Note { get; init; }

    public static GitConflictsResult FromError(string message) => new() { Error = message };
}

public sealed record GitConflictListResult : GitConflictsResult
{
    public int? ConflictCount { get; init; }
    public List<GitConflictFileInfo>? Files { get; init; }
}

public sealed record GitConflictShowResult : GitConflictsResult
{
    public bool? Binary { get; init; }
    public bool? TooLarge { get; init; }
    public int? LineCount { get; init; }
    public int? ConflictCount { get; init; }
    public List<GitConflictHunk>? Hunks { get; init; }
}

public sealed record GitConflictResolveResult : GitConflictsResult
{
    public string? Strategy { get; init; }
    public int? ResolvedHunks { get; init; }
    public int? RemainingHunks { get; init; }
    public bool? Staged { get; init; }
    public string? StageError { get; init; }
}

/// <summary>A refusal that names how many hunks the file has (a number, where show has a list).</summary>
public sealed record GitConflictFailureResult : GitConflictsResult
{
    public int? Hunks { get; init; }
}

/// <summary>One stored patch of <c>git_patch action=list</c>.</summary>
public sealed record GitPatchEntry(string Name, string Path, long Bytes, string Modified, int Files);

/// <summary>
/// The patch shelf as data. A base for every refusal, one record per action; <c>hunks</c>-style key
/// collisions do not exist here, so each record carries only the members its action emits.
/// </summary>
public record GitPatchResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Name { get; init; }
    public string? Directory { get; init; }

    public static GitPatchResult FromError(string message) => new() { Error = message };
}

public sealed record GitPatchCreateResult : GitPatchResult
{
    public string? Action { get; init; }
    public string? Path { get; init; }
    public string? Source { get; init; }
    public long? Bytes { get; init; }
    public List<string>? Files { get; init; }
    public string? Command { get; init; }
    public string? Note { get; init; }
}

public sealed record GitPatchListResult : GitPatchResult
{
    public int? Count { get; init; }
    public List<GitPatchEntry>? Patches { get; init; }
}

public sealed record GitPatchShowResult : GitPatchResult
{
    public string? Path { get; init; }
    public long? Bytes { get; init; }
    public List<string>? Files { get; init; }
    public string? Text { get; init; }
}

public sealed record GitPatchApplyResult : GitPatchResult
{
    public bool? Applied { get; init; }
    public bool? CheckOnly { get; init; }
    public bool? Reversed { get; init; }
    public bool? ThreeWay { get; init; }
    public List<string>? Files { get; init; }
    public string? Command { get; init; }
    public string? FirstAttempt { get; init; }
    public List<GitUnmergedPath>? Conflicts { get; init; }
    public string? Hint { get; init; }
    public string? Output { get; init; }
}

public sealed record GitPatchDeleteResult : GitPatchResult
{
    public bool? Deleted { get; init; }
}

/// <summary>One worktree of <c>git_worktree action=list</c>.</summary>
public sealed record GitWorktreeInfo(string Path, string? Branch, string? Head, bool Detached);

public sealed record GitWorktreeResult : GitResult
{
    public string? RepoDir { get; init; }
    public string? Action { get; init; }
    public bool? Pruned { get; init; }
    public string? Output { get; init; }
    public int? Count { get; init; }
    public List<GitWorktreeInfo>? Worktrees { get; init; }
    public bool? Added { get; init; }
    public string? Path { get; init; }
    public string? Branch { get; init; }
    public bool? NewBranch { get; init; }
    public bool? Removed { get; init; }
    public bool? Force { get; init; }
    public string? Command { get; init; }
    public string? Hint { get; init; }

    public static GitWorktreeResult FromError(string message) => new() { Error = message };
}

public sealed record GitBisectResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Succeeded { get; init; }
    public string? Action { get; init; }
    public string? Command { get; init; }
    public bool? Finished { get; init; }
    public string? Output { get; init; }
    public string? Note { get; init; }

    public static GitBisectResult FromError(string message) => new() { Error = message };
}

/// <summary>One submodule of <c>git_submodule action=status</c>.</summary>
public sealed record GitSubmoduleInfo(string Sha, string Path, string State);

public sealed record GitSubmoduleResult : GitResult
{
    public string? RepoDir { get; init; }
    public bool? Succeeded { get; init; }
    public string? Action { get; init; }
    public string? Command { get; init; }
    public int? Count { get; init; }
    public List<GitSubmoduleInfo>? Submodules { get; init; }
    public string? Output { get; init; }

    public static GitSubmoduleResult FromError(string message) => new() { Error = message };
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
