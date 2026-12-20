using Snitch.Docker;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The git service against real repositories in temp folders (git is available on the machine; the
/// tests skip nothing — a missing git is a genuine failure here).
/// </summary>
public sealed class GitServiceTests
{

    [Fact]
    public async Task GitSquash_FoldsTheLastCommitsIntoOne()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");
        repo.Write("a.txt", "2");
        repo.Commit("second");
        repo.Write("a.txt", "3");
        repo.Commit("third");

        var result = await repo.Service.SquashAsync(3, "all three, together", repo.Directory);
        ResultAssert.Succeeded(result);

        Assert.Equal("1", repo.Capture("rev-list", "--count", "HEAD").Trim());
        Assert.Equal("all three, together", repo.Capture("log", "-1", "--pretty=%s").Trim());
        Assert.Equal("3", repo.Capture("show", "HEAD:a.txt").Trim());
    }

    [Fact]
    public async Task GitSquash_RefusesADirtyWorkingTree()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");
        repo.Write("a.txt", "2");
        repo.Commit("second");
        repo.Write("a.txt", "uncommitted");

        var error = ResultAssert.Error(await repo.Service.SquashAsync(2, "fold", repo.Directory));
        Assert.Contains("not clean", error);
    }

    [Fact]
    public async Task GitAmend_RewordsTheLastCommitAndKeepsItsContent()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "content");
        repo.Commit("typo in mesage");

        var result = await repo.Service.AmendAsync("typo in message", repo.Directory);
        ResultAssert.Succeeded(result);

        Assert.Equal("typo in message", repo.Capture("log", "-1", "--pretty=%s").Trim());
        Assert.Equal("content", repo.Capture("show", "HEAD:a.txt").Trim());
        Assert.Equal("1", repo.Capture("rev-list", "--count", "HEAD").Trim());
    }

    [Fact]
    public async Task GitAmend_AddsTrackedChangesAndKeepsTheMessage()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("the message stays");
        repo.Write("a.txt", "2");
        repo.Write("new.txt", "untracked");

        var result = await repo.Service.AmendAsync(null, repo.Directory, stageTracked: true);
        ResultAssert.Succeeded(result);

        Assert.Equal("the message stays", repo.Capture("log", "-1", "--pretty=%s").Trim());
        Assert.Equal("2", repo.Capture("show", "HEAD:a.txt").Trim());
        Assert.Equal("1", repo.Capture("rev-list", "--count", "HEAD").Trim());
        Assert.Contains("new.txt", repo.Capture("status", "--porcelain"));
    }

    [Fact]
    public async Task GitAmend_WithNoMessageAndNothingToAddIsRefused()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");

        var error = ResultAssert.Error(await repo.Service.AmendAsync(null, repo.Directory));
        Assert.Contains("Nothing to amend", error);
    }

    [Fact]
    public async Task GitSquash_FoldsWorkingChangesInWhenAsked()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");
        repo.Write("a.txt", "2");
        repo.Commit("second");
        repo.Write("a.txt", "3");
        repo.Commit("third");
        repo.Write("a.txt", "uncommitted");

        var result = await repo.Service.SquashAsync(2, "second and third, plus the fix", repo.Directory, stageTracked: true);
        ResultAssert.Succeeded(result);

        Assert.Equal("2", repo.Capture("rev-list", "--count", "HEAD").Trim());
        Assert.Equal("uncommitted", repo.Capture("show", "HEAD:a.txt").Trim());
        Assert.Equal("", repo.Capture("status", "--porcelain").Trim());
    }

    [Fact]
    public async Task GitCommit_StagesTheGivenPathsAndCommitsThemInOneCall()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Write("b.txt", "1");
        repo.Commit("baseline");

        repo.Write("a.txt", "2");
        repo.Write("b.txt", "2");

        var result = await repo.Service.CommitAsync("a only", stageAll: false, allowEmpty: false,
            repo.Directory, paths: ["a.txt"]);
        ResultAssert.Succeeded(result);

        Assert.Equal("2", repo.Capture("show", "HEAD:a.txt").Trim());
        // b.txt was never staged, so it is not in the commit and is still a working-tree change.
        Assert.Equal("1", repo.Capture("show", "HEAD:b.txt").Trim());
        Assert.Contains("b.txt", repo.Capture("status", "--porcelain"));
    }

    [Fact]
    public async Task GitBranch_CreatesRenamesListsAndDeletes()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");

        ResultAssert.Succeeded(await repo.Service.CreateBranchAsync("feature", checkout: true, startPoint: null, repo.Directory));
        Assert.Equal("feature", repo.Capture("rev-parse", "--abbrev-ref", "HEAD").Trim());

        ResultAssert.Succeeded(await repo.Service.RenameBranchAsync("feature", "feature-renamed", repo.Directory));
        Assert.Equal("feature-renamed", repo.Capture("rev-parse", "--abbrev-ref", "HEAD").Trim());

        var branches = ResultAssert.Wire(await repo.Service.BranchesAsync(repo.Directory));
        var names = branches.GetProperty("branches").EnumerateArray().Select(b => b.GetProperty("name").GetString()).ToList();
        Assert.Contains("feature-renamed", names);
        Assert.Contains("main", names);
        Assert.Equal("feature-renamed", branches.GetProperty("current").GetString());

        ResultAssert.Succeeded(await repo.Service.CheckoutAsync("main", create: false, repo.Directory));
        ResultAssert.Succeeded(await repo.Service.DeleteBranchAsync("feature-renamed", force: false, repo.Directory));

        var after = ResultAssert.Wire(await repo.Service.BranchesAsync(repo.Directory));
        Assert.DoesNotContain(after.GetProperty("branches").EnumerateArray(),
            b => b.GetProperty("name").GetString() == "feature-renamed");
    }

    [Fact]
    public async Task GitMerge_FastForwardsAndReportsTheResult()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");

        ResultAssert.Succeeded(await repo.Service.CreateBranchAsync("topic", checkout: true, startPoint: null, repo.Directory));
        repo.Write("b.txt", "from topic");
        repo.Commit("topic work");
        ResultAssert.Succeeded(await repo.Service.CheckoutAsync("main", create: false, repo.Directory));

        var merged = await repo.Service.MergeAsync("topic", "no-ff", "merge topic", abort: false, repo.Directory);
        ResultAssert.Succeeded(merged);
        Assert.True(ResultAssert.Wire(merged).GetProperty("merged").GetBoolean());

        Assert.Equal("from topic", repo.Capture("show", "HEAD:b.txt").Trim());
        // --no-ff always produces a merge commit.
        Assert.Equal("merge topic", repo.Capture("log", "-1", "--pretty=%s").Trim());
    }

    [Fact]
    public async Task GitReset_HardRequiresConfirm()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");
        repo.Write("a.txt", "2");
        repo.Commit("second");

        var refusal = ResultAssert.Error(await repo.Service.ResetAsync("HEAD~1", "hard", confirm: false, repo.Directory));
        Assert.Contains("confirm=true", refusal);
        Assert.Equal("2", repo.Capture("rev-list", "--count", "HEAD").Trim());

        ResultAssert.Succeeded(await repo.Service.ResetAsync("HEAD~1", "soft", confirm: false, repo.Directory));
        Assert.Equal("1", repo.Capture("rev-list", "--count", "HEAD").Trim());
        // soft keeps the undone work staged
        Assert.Contains("a.txt", repo.Capture("diff", "--cached", "--name-only"));
    }

    [Fact]
    public async Task GitStash_PushesAndPopsTheWorkingTree()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "committed");
        repo.Commit("first");
        repo.Write("a.txt", "work in progress");

        var push = await repo.Service.StashAsync("push", "wip note", null, repo.Directory);
        ResultAssert.Succeeded(push);
        Assert.Equal("committed", File.ReadAllText(Path.Combine(repo.Directory, "a.txt")));
        Assert.Single(ResultAssert.Wire(push).GetProperty("entries").EnumerateArray());

        ResultAssert.Succeeded(await repo.Service.StashAsync("pop", null, null, repo.Directory));
        Assert.Equal("work in progress", File.ReadAllText(Path.Combine(repo.Directory, "a.txt")));
    }

    [Fact]
    public async Task GitTag_CreatesListsAndDeletes()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");

        ResultAssert.Succeeded(await repo.Service.TagAsync("create", "v1.0.0", "first release", null, repo.Directory));

        var tags = ResultAssert.Wire(await repo.Service.TagAsync("list", null, null, null, repo.Directory));
        Assert.Equal(1, tags.GetProperty("count").GetInt32());
        Assert.Equal("v1.0.0", tags.GetProperty("tags")[0].GetProperty("name").GetString());

        ResultAssert.Succeeded(await repo.Service.TagAsync("delete", "v1.0.0", null, null, repo.Directory));
        var after = ResultAssert.Wire(await repo.Service.TagAsync("list", null, null, null, repo.Directory));
        Assert.Equal(0, after.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task GitShowAndRun_ReturnTheInspectionData()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");

        var show = ResultAssert.Wire(await repo.Service.ShowAsync("HEAD", null, repo.Directory));
        Assert.Equal("first", show.GetProperty("body").GetString()!.Split('\n')[0].Trim());

        var run = ResultAssert.Wire(await repo.Service.RunAsync("rev-parse --abbrev-ref HEAD", repo.Directory, 30));
        Assert.True(run.GetProperty("succeeded").GetBoolean());
        Assert.Equal("main", run.GetProperty("stdout").GetString()!.Trim());
    }

    [Fact]
    public async Task GitSync_ForceNeedsConfirmation()
    {
        using var repo = new TestGitRepo();
        repo.Write("a.txt", "1");
        repo.Commit("first");

        var refusal = ResultAssert.Error(await repo.Service.SyncAsync("push", "origin", "main", tags: false, force: true, confirm: false, repo.Directory));
        Assert.Contains("confirm=true", refusal);
    }

    [Fact]
    public async Task Docker_ReportsAStructuredAnswerWhetherOrNotTheEngineIsUp()
    {
        var service = new DockerService();

        var status = ResultAssert.Wire(await service.RunAsync(includeStopped: true));
        if (status.GetProperty("available").GetBoolean())
        {
            Assert.True(status.TryGetProperty("containers", out _));
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(status.GetProperty("reason").GetString()));
        }

        var ps = ResultAssert.Wire(await service.PsAsync(all: false, filter: null));
        Assert.True(ps.TryGetProperty("containers", out _) || ps.TryGetProperty("error", out _));
    }
}
