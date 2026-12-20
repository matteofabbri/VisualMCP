using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Git;

namespace VisualMCP.Tools.Git;

[McpServerToolType]
public static class GitSquashTool
{
    [McpServerTool(Name = "git_squash"), Description(
        "Squash the last N commits into one with a new message (soft reset + commit). By default it is refused when " +
        "the working tree is not clean, because its changes would be folded into the squashed commit; to fold them " +
        "in on purpose, pass paths=[...], stageTracked=true (git add -u) or stageAll=true (git add -A) and they are " +
        "staged and squashed in the same call. Returns the new commit. Does NOT push: follow with " +
        "git_sync{action: push, force: true, confirm: true} for a published branch. " +
        "Use this INSTEAD OF an interactive rebase when the commits to merge are the most recent ones.")]
    public static Task<GitSquashResult> GitSquash(
        IGitService git,
        [Description("How many trailing commits to fold together (2 or more).")] int count,
        [Description("Message for the resulting commit (multi-line allowed).")] string message,
        [Description("Stage exactly these files and fold them into the squashed commit.")] string[]? paths = null,
        [Description("Stage every change to tracked files (git add -u) and fold it in.")] bool stageTracked = false,
        [Description("Stage every change, new files included (git add -A), and fold it in.")] bool stageAll = false,
        [Description("Repository path. Defaults to the loaded solution's repository.")] string? repoPath = null)
        => git.SquashAsync(count, message, repoPath, paths, stageAll, stageTracked);
}
