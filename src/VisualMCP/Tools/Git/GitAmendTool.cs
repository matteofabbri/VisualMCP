using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Git;

namespace VisualMCP.Tools.Git;

[McpServerToolType]
public static class GitAmendTool
{
    [McpServerTool(Name = "git_amend"), Description(
        "Amend the last commit in ONE call: reword it, add working changes to it, or both. message replaces the " +
        "message; leave it out to keep the current one (--no-edit). paths=[...] stages exactly those files, " +
        "stageTracked=true stages every change to tracked files (git add -u), stageAll=true stages everything " +
        "including new files (git add -A); paths wins. Refused when there is no message and nothing to add. " +
        "Does NOT push: follow with git_sync{action: push, force: true, confirm: true} when the commit was " +
        "already published. Use this INSTEAD OF shell 'git add -u; git commit --amend --no-edit' or " +
        "'git commit --amend -m'.")]
    public static Task<GitCommitResult> GitAmend(
        IGitService git,
        [Description("The new commit message (multi-line allowed). Omit to keep the current message.")] string? message = null,
        [Description("Stage exactly these files and add them to the commit.")] string[]? paths = null,
        [Description("Stage every change to tracked files (git add -u) and add it to the commit.")] bool stageTracked = false,
        [Description("Stage every change, new files included (git add -A), and add it to the commit.")] bool stageAll = false,
        [Description("Repository path. Defaults to the loaded solution's repository.")] string? repoPath = null)
        => git.AmendAsync(message, repoPath, paths, stageAll, stageTracked);
}
