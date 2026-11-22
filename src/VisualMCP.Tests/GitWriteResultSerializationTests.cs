using Snitch.Git;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The write half of the git contract: each record keeps the wire shape its anonymous object had —
/// camelCase members, nulls absent — and a refusal is the record with only <c>error</c>.
/// </summary>
public sealed class GitWriteResultSerializationTests
{
    [Fact]
    public void Stage_success_carries_the_staged_names_and_a_refusal_only_the_error()
    {
        var ok = ResultAssert.Wire(new GitStageResult
        {
            RepoDir = "C:/repo", Command = "git add -A", StagedCount = 2, Staged = ["a.txt", "b.txt"],
        });

        Assert.Equal("C:/repo", ok.GetProperty("repoDir").GetString());
        Assert.Equal(2, ok.GetProperty("stagedCount").GetInt32());
        Assert.Equal(2, ok.GetProperty("staged").GetArrayLength());

        var refused = ResultAssert.Wire(GitStageResult.FromError("Provide one or more paths, or set all=true."));
        Assert.Equal("Provide one or more paths, or set all=true.", refused.GetProperty("error").GetString());
        Assert.False(refused.TryGetProperty("staged", out _));
    }

    [Fact]
    public void Commit_success_reports_the_hash_and_a_conventional_refusal_carries_the_violations()
    {
        var ok = ResultAssert.Wire(new GitCommitResult
        {
            RepoDir = "C:/repo", Committed = true, Amended = false, Hash = "abc", ShortHash = "abc",
            Branch = "main", Output = "[main abc] message",
        });

        Assert.True(ok.GetProperty("committed").GetBoolean());
        Assert.False(ok.GetProperty("amended").GetBoolean());
        Assert.Equal("main", ok.GetProperty("branch").GetString());

        var refused = ResultAssert.Wire(new GitCommitResult
        {
            Error = "The commit message does not follow Conventional Commits; nothing was committed.",
            Violations = [new CommitViolation("header-format", 1, "bad header")],
            Types = CommitConvention.DefaultTypes,
            Hint = "Fix the message, or pass conventional=false to commit anyway.",
        });

        Assert.True(refused.TryGetProperty("violations", out var violations));
        Assert.Equal("header-format", violations[0].GetProperty("rule").GetString());
        Assert.True(refused.TryGetProperty("types", out _));
        Assert.True(refused.TryGetProperty("hint", out _));
    }

    [Fact]
    public void Branch_create_and_delete_keep_their_own_members_and_drop_the_others()
    {
        var created = ResultAssert.Wire(new GitBranchWriteResult
        {
            RepoDir = "C:/repo", Branch = "feature", CheckedOut = true, CurrentBranch = "feature",
            StartPoint = "main", Command = "git checkout -b \"feature\" \"main\"", Output = "Switched to a new branch",
        });

        Assert.Equal("feature", created.GetProperty("branch").GetString());
        Assert.True(created.GetProperty("checkedOut").GetBoolean());
        Assert.False(created.TryGetProperty("deleted", out _));

        var deleted = ResultAssert.Wire(new GitBranchWriteResult
        {
            RepoDir = "C:/repo", Deleted = "feature", Force = true, Output = "Deleted branch feature",
        });

        Assert.Equal("feature", deleted.GetProperty("deleted").GetString());
        Assert.True(deleted.GetProperty("force").GetBoolean());
        Assert.False(deleted.TryGetProperty("checkedOut", out _));
    }

    [Fact]
    public void Squash_success_keeps_the_counts_and_a_dirty_tree_lists_the_changes()
    {
        var ok = ResultAssert.Wire(new GitSquashResult
        {
            RepoDir = "C:/repo", Squashed = 3, BecameRootCommit = false, Hash = "abc", ShortHash = "abc",
            Branch = "main", RemainingCommits = 1,
        });

        Assert.Equal(3, ok.GetProperty("squashed").GetInt32());
        Assert.Equal(1, ok.GetProperty("remainingCommits").GetInt32());
        Assert.False(ok.TryGetProperty("note", out _));

        var refused = ResultAssert.Wire(new GitSquashResult
        {
            Error = "The working tree is not clean; its changes would be folded into the squashed commit. Commit or stash them first.",
            Changes = [" M a.txt"],
        });

        Assert.Equal(" M a.txt", refused.GetProperty("changes")[0].GetString());
        Assert.False(refused.TryGetProperty("squashed", out _));
    }
}
