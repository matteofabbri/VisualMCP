using System.Text;
using Snitch.Execution;
using Snitch.Workspace;

namespace Snitch.Git;

/// <summary>
/// Git operations over a repository (the loaded solution's repo by default). Reads are free; the
/// rewriting operations (squash, amend, reset, rebase) refuse when they would silently swallow
/// uncommitted work, and a hard reset or a force push additionally requires <c>confirm=true</c>.
/// </summary>
public interface IGitService
{
    // reads
    Task<GitStatusResult> StatusAsync(string? repoPath);
    Task<GitLogResult> LogAsync(int maxCount, string? path, string? repoPath);
    Task<GitDiffResult> DiffAsync(string target, string? path, bool summaryOnly, string? repoPath);
    Task<GitShowResult> ShowAsync(string rev, string? path, string? repoPath);
    Task<GitBlameResult> BlameAsync(string path, int? fromLine, int? toLine, string? repoPath);
    Task<GitBranchesResult> BranchesAsync(string? repoPath);
    Task<GitRemotesResult> RemotesAsync(string? repoPath);

    // staging and history
    Task<GitStageResult> StageAsync(string[]? paths, bool all, string? repoPath);

    /// <summary>
    /// Commit the staged changes. <paramref name="paths"/> stages exactly those files first and
    /// <paramref name="stageAll"/> stages everything first, so staging is never a separate call;
    /// <paramref name="paths"/> wins when both are given. With neither, what is staged is what commits.
    /// </summary>
    Task<GitCommitResult> CommitAsync(string message, bool stageAll, bool allowEmpty, string? repoPath, string[]? paths = null);
    /// <summary>
    /// Fold the last <paramref name="count"/> commits into one. With a staging option the working changes
    /// it names are staged and folded in too; without one a dirty tree is refused.
    /// </summary>
    Task<GitSquashResult> SquashAsync(int count, string message, string? repoPath,
        string[]? paths = null, bool stageAll = false, bool stageTracked = false);

    /// <summary>
    /// Amend the last commit. A null or empty <paramref name="message"/> keeps the current one (--no-edit);
    /// the staging options add working changes to the commit in the same call.
    /// </summary>
    Task<GitCommitResult> AmendAsync(string? message, string? repoPath,
        string[]? paths = null, bool stageAll = false, bool stageTracked = false);

    // branches
    Task<GitBranchWriteResult> CreateBranchAsync(string name, bool checkout, string? startPoint, string? repoPath);
    Task<GitBranchWriteResult> DeleteBranchAsync(string name, bool force, string? repoPath);
    Task<GitBranchWriteResult> RenameBranchAsync(string from, string name, string? repoPath);
    Task<GitBranchWriteResult> CheckoutAsync(string reference, bool create, string? repoPath);

    // integration
    Task<GitMergeResult> MergeAsync(string branch, string strategy, string? message, bool abort, string? repoPath);
    Task<GitRebaseResult> RebaseAsync(string? onto, string action, string plan, string? repoPath);
    Task<GitCherryPickResult> CherryPickAsync(string[] commits, string action, string? repoPath);
    Task<GitRevertResult> RevertAsync(string[] commits, string? repoPath);
    Task<GitResetResult> ResetAsync(string target, string mode, bool confirm, string? repoPath);

    // conflicts: a merge editor as data
    Task<GitConflictsResult> ConflictsAsync(string action, string? path, string strategy, int? hunkIndex, string? content, bool stage, string? repoPath);

    // patches: named shelves on disk
    Task<GitPatchResult> PatchAsync(string action, string? name, string? target, string? path, bool reverse, bool check, bool confirm, string? directory, string? repoPath);

    // stash, tags, remotes
    Task<GitStashResult> StashAsync(string action, string? message, string? name, string? repoPath);
    Task<GitTagResult> TagAsync(string action, string? name, string? message, string? reference, string? repoPath);
    Task<GitResult> RemoteAsync(string action, string? name, string? url, string? repoPath);
    Task<GitSyncResult> SyncAsync(string action, string? remote, string? branch, bool tags, bool force, bool confirm, string? repoPath);

    /// <summary>Escape hatch: any git command, verbatim, inside the repository.</summary>
    Task<GitRunResult> RunAsync(string args, string? repoPath, int timeoutSeconds);

    // worktrees, bisect, submodules
    Task<GitWorktreeResult> WorktreeAsync(string action, string? path, string? branch, bool newBranch, bool force, string? repoPath);
    Task<GitBisectResult> BisectAsync(string action, string? bad, string? good, string? repoPath);
    Task<GitSubmoduleResult> SubmoduleAsync(string action, string? repoPath);
}

/// <summary>Default <see cref="IGitService"/> implementation, shelling out to the git CLI.</summary>
public sealed class GitService : IGitService
{
    private readonly SnitchOptions _options;
    private readonly IRoslynWorkspace _workspace;

    public GitService(SnitchOptions options, IRoslynWorkspace workspace)
    {
        _options = options;
        _workspace = workspace;
    }

    // ── status ───────────────────────────────────────────────────────────────
    public async Task<GitStatusResult> StatusAsync(string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitStatusResult.FromError(error.Message);

        var (exitCode, timedOut, stdout, stderr, _) =
            await GitCli.RunAsync(repoDir!, "status --porcelain=v1 --branch", 30);

        if (timedOut) return GitStatusResult.FromError("git status timed out.");
        if (exitCode != 0) return GitStatusResult.FromError($"git status failed: {stderr.Trim()}");

        string? branch = null, upstream = null;
        int? ahead = null, behind = null;
        var staged     = new List<GitChange>();
        var modified   = new List<GitChange>();
        var untracked  = new List<string>();
        var conflicted = new List<GitConflict>();

        foreach (var raw in stdout.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                ParseBranchLine(line[3..], ref branch, ref upstream, ref ahead, ref behind);
                continue;
            }

            if (line.Length < 3) continue;
            var x = line[0]; var y = line[1]; var path = line[3..];

            if (x == '?' && y == '?') { untracked.Add(path); continue; }
            if (x == '!' && y == '!') continue;

            if (x == 'U' || y == 'U' || (x == 'A' && y == 'A') || (x == 'D' && y == 'D'))
            { conflicted.Add(new GitConflict(path, $"{x}{y}")); continue; }

            if (x != ' ' && x != '?') staged.Add(new GitChange(path, DescribeCode(x)));
            if (y != ' ' && y != '?') modified.Add(new GitChange(path, DescribeCode(y)));
        }

        var clean = staged.Count == 0 && modified.Count == 0 && untracked.Count == 0 && conflicted.Count == 0;

        return new GitStatusResult
        {
            RepoDir = repoDir, Branch = branch, Upstream = upstream, Ahead = ahead, Behind = behind,
            Clean = clean,
            StagedCount = staged.Count, ModifiedCount = modified.Count,
            UntrackedCount = untracked.Count, ConflictedCount = conflicted.Count,
            Staged = staged, Modified = modified, Untracked = untracked, Conflicted = conflicted,
        };
    }

    private static void ParseBranchLine(string s, ref string? branch, ref string? upstream, ref int? ahead, ref int? behind)
    {
        var bracket = s.IndexOf(" [", StringComparison.Ordinal);
        var head = bracket >= 0 ? s[..bracket] : s;
        var sep = head.IndexOf("...", StringComparison.Ordinal);
        if (sep >= 0) { branch = head[..sep]; upstream = head[(sep + 3)..]; }
        else branch = head.Trim();

        if (bracket >= 0)
        {
            var inside = s[(bracket + 2)..].TrimEnd(']');
            foreach (var part in inside.Split(',', StringSplitOptions.TrimEntries))
            {
                if (part.StartsWith("ahead ", StringComparison.Ordinal) && int.TryParse(part[6..], out var a)) ahead = a;
                else if (part.StartsWith("behind ", StringComparison.Ordinal) && int.TryParse(part[7..], out var b)) behind = b;
            }
        }
    }

    private static string DescribeCode(char c) => c switch
    {
        'M' => "modified", 'A' => "added", 'D' => "deleted", 'R' => "renamed",
        'C' => "copied", 'T' => "type-changed", 'U' => "unmerged", _ => c.ToString(),
    };

    // ── log / show / blame ───────────────────────────────────────────────────
    private const char RecordSep = (char)0x1e;
    private const char UnitSep   = (char)0x1f;

    public async Task<GitLogResult> LogAsync(int maxCount, string? path, string? repoPath)
    {
        if (maxCount < 1) maxCount = 1;
        if (maxCount > 200) maxCount = 200;

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitLogResult.FromError(error.Message);

        const string fmt = "%H%x1f%h%x1f%an%x1f%ad%x1f%s%x1e";
        var pathArg = string.IsNullOrWhiteSpace(path) ? "" : $" -- {Q(path!)}";
        var args = $"log -n {maxCount} --date=iso --pretty=format:{fmt}{pathArg}";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 30);
        if (timedOut) return GitLogResult.FromError("git log timed out.");
        if (exitCode != 0) return GitLogResult.FromError($"git log failed: {stderr.Trim()}");

        var commits = new List<GitCommit>();
        foreach (var record in stdout.Split(RecordSep, StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = record.Trim('\r', '\n').Split(UnitSep);
            if (fields.Length < 5) continue;
            commits.Add(new GitCommit(fields[0], fields[1], fields[2], fields[3], fields[4]));
        }

        return new GitLogResult { RepoDir = repoDir, PathFilter = path, Count = commits.Count, Commits = commits };
    }

    public async Task<GitShowResult> ShowAsync(string rev, string? path, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(rev)) return GitShowResult.FromError("A revision is required (e.g. HEAD, a hash, a tag).");
        if (LooksLikeFlag(rev)) return GitShowResult.FromError($"'{rev}' is not a revision.");

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitShowResult.FromError(error.Message);

        var args = $"show --stat --format=\"%H%n%an%n%ad%n%n%B\" {rev}";
        if (!string.IsNullOrWhiteSpace(path)) args += $" -- {Q(path!)}";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 45);
        if (timedOut) return GitShowResult.FromError("git show timed out.");
        if (exitCode != 0) return new GitShowResult { Error = $"git show failed: {stderr.Trim()}", Rev = rev };

        var lines = stdout.Replace("\r\n", "\n").Split('\n');
        return new GitShowResult
        {
            Rev = rev,
            Hash = lines.ElementAtOrDefault(0),
            Author = lines.ElementAtOrDefault(1),
            Date = lines.ElementAtOrDefault(2),
            Body = ProcessRunner.Truncate(string.Join('\n', lines.Skip(3)).TrimStart('\n'), 24_000),
        };
    }

    public async Task<GitBlameResult> BlameAsync(string path, int? fromLine, int? toLine, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(path)) return GitBlameResult.FromError("A file path is required.");

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBlameResult.FromError(error.Message);

        var args = "blame --date=short";
        if (fromLine is { } from)
        {
            if (from < 1) from = 1;
            var to = toLine ?? from;
            if (to < from) to = from;
            args += $" -L {from},{to}";
        }

        args += $" -- {Q(path)}";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 60);
        if (timedOut) return GitBlameResult.FromError("git blame timed out.");
        if (exitCode != 0) return new GitBlameResult { Error = $"git blame failed: {stderr.Trim()}", Path = path };

        return new GitBlameResult
        {
            RepoDir = repoDir,
            Path = path,
            Range = fromLine is null ? null : $"{fromLine}-{toLine ?? fromLine}",
            Text = ProcessRunner.Truncate(stdout.TrimEnd(), 24_000),
        };
    }

    public async Task<GitBranchesResult> BranchesAsync(string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBranchesResult.FromError(error.Message);

        // %1f is the ref-filter spelling of the unit separator (--pretty wants %x1f instead);
        // it keeps the fields apart even when a subject contains spaces or a tab.
        const string format = "--format=%(refname:short)%1f%(HEAD)%1f%(upstream:short)%1f%(committerdate:short)%1f%(subject)";
        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, $"branch {format}", 30);
        if (timedOut) return GitBranchesResult.FromError("git branch timed out.");
        if (exitCode != 0) return GitBranchesResult.FromError($"git branch failed: {stderr.Trim()}");

        var branches = new List<GitBranch>();
        string? current = null;
        foreach (var raw in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = raw.TrimEnd('\r').Split(UnitSep);
            if (fields.Length < 5) continue;

            var isCurrent = fields[1].Trim() == "*";
            if (isCurrent) current = fields[0];

            branches.Add(new GitBranch(
                fields[0],
                isCurrent,
                string.IsNullOrWhiteSpace(fields[2]) ? null : fields[2],
                string.IsNullOrWhiteSpace(fields[3]) ? null : fields[3],
                string.IsNullOrWhiteSpace(fields[4]) ? null : fields[4]));
        }

        return new GitBranchesResult { RepoDir = repoDir, Current = current, Count = branches.Count, Branches = branches };
    }

    public async Task<GitRemotesResult> RemotesAsync(string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitRemotesResult.FromError(error.Message);

        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, "remote -v", 20);
        if (exitCode != 0) return GitRemotesResult.FromError($"git remote failed: {stderr.Trim()}");

        var remotes = new List<GitRemote>();
        foreach (var raw in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = raw.TrimEnd('\r').Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var kind = parts[1].Contains("(push)") ? "push" : "fetch";
            remotes.Add(new GitRemote(parts[0], parts[1].Split(' ')[0], kind));
        }

        return new GitRemotesResult { RepoDir = repoDir, Count = remotes.Count, Remotes = remotes };
    }

    // ── diff ─────────────────────────────────────────────────────────────────
    public async Task<GitDiffResult> DiffAsync(string target, string? path, bool summaryOnly, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitDiffResult.FromError(error.Message);

        var t = (target ?? "working").Trim();
        var args = "diff";
        if (string.Equals(t, "staged", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "cached", StringComparison.OrdinalIgnoreCase))
            args += " --cached";
        else if (!string.Equals(t, "working", StringComparison.OrdinalIgnoreCase) && t.Length > 0)
            args += $" {t}";

        if (summaryOnly) args += " --stat";
        if (!string.IsNullOrWhiteSpace(path)) args += $" -- {Q(path!)}";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 45);
        if (timedOut) return GitDiffResult.FromError("git diff timed out.");
        if (exitCode != 0)
            return new GitDiffResult { Error = $"git diff failed: {stderr.Trim()}", Command = $"git {args}" };

        return new GitDiffResult
        {
            RepoDir = repoDir, Target = t, PathFilter = path, SummaryOnly = summaryOnly, Command = $"git {args}",
            Empty = string.IsNullOrWhiteSpace(stdout), Diff = ProcessRunner.Truncate(stdout, 32_000),
        };
    }

    // ── stage ────────────────────────────────────────────────────────────────
    public async Task<GitStageResult> StageAsync(string[]? paths, bool all, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitStageResult.FromError(error.Message);

        string addArgs;
        if (all) addArgs = "add -A";
        else if (paths is { Length: > 0 })
            addArgs = "add -- " + string.Join(" ", paths.Where(p => !string.IsNullOrWhiteSpace(p)).Select(Q));
        else return new GitStageResult { Error = "Provide one or more paths, or set all=true." };

        var (exitCode, timedOut, _, stderr, _) = await GitCli.RunAsync(repoDir!, addArgs, 30);
        if (timedOut) return new GitStageResult { Error = "git add timed out." };
        if (exitCode != 0) return new GitStageResult { Error = $"git add failed: {stderr.Trim()}", Command = $"git {addArgs}" };

        var (_, _, names, _, _) = await GitCli.RunAsync(repoDir!, "diff --cached --name-only", 30);
        var staged = names.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => s.TrimEnd('\r')).ToList();

        return new GitStageResult
        {
            RepoDir = repoDir, Command = $"git {addArgs}", StagedCount = staged.Count, Staged = staged,
        };
    }

    // ── commit / amend / squash ──────────────────────────────────────────────
    public async Task<GitCommitResult> CommitAsync(string message, bool stageAll, bool allowEmpty, string? repoPath,
        string[]? paths = null)
    {
        if (string.IsNullOrWhiteSpace(message)) return new GitCommitResult { Error = "A commit message is required." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitCommitResult.FromError(error.Message);

        var (stageError, stageCommand) = await StageAsync(repoDir!, paths, stageAll, stageTracked: false);
        if (stageError is not null) return new GitCommitResult { Error = stageError, Command = stageCommand };

        var (stagedCheck, _, _, _, _) = await GitCli.RunAsync(repoDir!, "diff --cached --quiet", 30);
        if (stagedCheck == 0 && !allowEmpty)
            return new GitCommitResult
            {
                Error = "Nothing staged to commit. Stage changes first, or set paths=[...] / stageAll=true / allowEmpty=true.",
            };

        return await CommitWithMessageAsync(repoDir!, message, allowEmpty, amend: false);
    }

    /// <summary>
    /// Amend the last commit: a new message, the working changes named by the staging options, or both.
    /// With neither there is nothing to do and the call is refused rather than rewriting HEAD for nothing.
    /// </summary>
    public async Task<GitCommitResult> AmendAsync(string? message, string? repoPath,
        string[]? paths = null, bool stageAll = false, bool stageTracked = false)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitCommitResult.FromError(error.Message);

        if (await CountAsync(repoDir!, "HEAD") == 0)
            return new GitCommitResult { Error = "The repository has no commits yet: nothing to amend." };

        var (stageError, stageCommand) = await StageAsync(repoDir!, paths, stageAll, stageTracked);
        if (stageError is not null) return new GitCommitResult { Error = stageError, Command = stageCommand };

        var keepMessage = string.IsNullOrWhiteSpace(message);
        if (keepMessage)
        {
            var (stagedCheck, _, _, _, _) = await GitCli.RunAsync(repoDir!, "diff --cached --quiet", 30);
            if (stagedCheck == 0)
                return new GitCommitResult
                {
                    Error = "Nothing to amend: no message was given and nothing is staged. Pass a message to reword, " +
                            "or paths=[...] / stageTracked=true / stageAll=true to add changes.",
                };
            return await CommitWithMessageAsync(repoDir!, null, allowEmpty: false, amend: true);
        }

        return await CommitWithMessageAsync(repoDir!, message!, allowEmpty: false, amend: true);
    }

    /// <summary>
    /// Fold the last <paramref name="count"/> commits into one with a new message. Refused on a dirty
    /// tree: with staged changes present they would be swallowed by the new commit.
    /// </summary>
    public async Task<GitSquashResult> SquashAsync(int count, string message, string? repoPath,
        string[]? paths = null, bool stageAll = false, bool stageTracked = false)
    {
        if (count < 2) return new GitSquashResult { Error = "count must be at least 2: squashing one commit would only reword it (use git_amend)." };
        if (string.IsNullOrWhiteSpace(message)) return new GitSquashResult { Error = "A commit message is required." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitSquashResult.FromError(error.Message);

        // Asked to include working changes: stage them, and build the commit from the index below.
        var includeChanges = (paths?.Any(p => !string.IsNullOrWhiteSpace(p)) ?? false) || stageAll || stageTracked;
        if (includeChanges)
        {
            var (stageError, _) = await StageAsync(repoDir!, paths, stageAll, stageTracked);
            if (stageError is not null) return new GitSquashResult { Error = stageError };
        }

        var (statusExit, _, status, statusErr, _) = await GitCli.RunAsync(repoDir!, "status --porcelain", 30);
        if (statusExit != 0) return new GitSquashResult { Error = $"Could not read the working tree state: {statusErr.Trim()}" };

        if (!includeChanges && !string.IsNullOrWhiteSpace(status))
            return new GitSquashResult
            {
                Error = "The working tree is not clean; its changes would be folded into the squashed commit. " +
                        "Commit or stash them first, or pass paths=[...] / stageTracked=true / stageAll=true to fold them in.",
                Changes = status.Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(10).Select(l => l.TrimEnd('\r')).ToList(),
            };

        var total = await CountAsync(repoDir!, "HEAD");
        if (total < count)
            return new GitSquashResult { Error = $"Only {total} commit(s) on this branch; cannot squash the last {count}." };

        // The index tree when changes are folded in (it holds HEAD plus what was just staged), HEAD's otherwise.
        var (treeExit, _, treeOut, treeErr, _) = includeChanges
            ? await GitCli.RunAsync(repoDir!, "write-tree", 20)
            : await GitCli.RunAsync(repoDir!, "rev-parse HEAD^{tree}", 20);
        if (treeExit != 0) return new GitSquashResult { Error = $"Could not read the HEAD tree: {treeErr.Trim()}" };

        // The new commit is built from HEAD's tree, so the content is exactly the current one. Its
        // parent is the commit before the squashed range — or nothing when the whole branch is
        // squashed into a new root commit (HEAD~count does not exist in that case).
        var parent = total == count ? string.Empty : $"-p HEAD~{count}";
        var msgFile = Path.Combine(Path.GetTempPath(), $"{_options.TempFilePrefix}-squash-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(msgFile, message);

        try
        {
            var (commitExit, timedOut, commitOut, commitErr, _) =
                await GitCli.RunAsync(repoDir!, $"commit-tree {treeOut.Trim()} {parent} -F \"{msgFile}\"", 45);

            if (timedOut) return new GitSquashResult { Error = "git commit-tree timed out." };
            if (commitExit != 0) return new GitSquashResult { Error = $"git commit-tree failed: {commitErr.Trim()}" };

            var squashed = commitOut.Trim();
            var (resetExit, _, _, resetErr, _) = await GitCli.RunAsync(repoDir!, $"reset --soft {squashed}", 30);
            if (resetExit != 0) return new GitSquashResult { Error = $"git reset --soft {squashed} failed: {resetErr.Trim()}" };

            var (_, _, shortHash, _, _) = await GitCli.RunAsync(repoDir!, "rev-parse --short HEAD", 20);
            var (_, _, branch, _, _) = await GitCli.RunAsync(repoDir!, "rev-parse --abbrev-ref HEAD", 20);

            return new GitSquashResult
            {
                RepoDir = repoDir,
                Squashed = count,
                BecameRootCommit = total == count,
                Hash = squashed,
                ShortHash = shortHash.Trim(),
                Branch = branch.Trim(),
                RemainingCommits = await CountAsync(repoDir!, "HEAD"),
                Note = total == count ? "Every commit was squashed: the branch now has a single root commit." : null,
                IncludedWorkingChanges = includeChanges,
            };
        }
        finally { try { File.Delete(msgFile); } catch { } }
    }

    /// <summary>
    /// Stage before a commit, amend or squash: exactly <paramref name="paths"/> when given, else every
    /// change (add -A) or only tracked files (add -u). Returns the error and the command that failed, or nulls.
    /// </summary>
    private static async Task<(string? Error, string? Command)> StageAsync(string repoDir, string[]? paths, bool stageAll, bool stageTracked)
    {
        var selected = paths?.Where(path => !string.IsNullOrWhiteSpace(path)).ToArray() ?? [];
        var addArgs = selected.Length > 0 ? "add -- " + string.Join(" ", selected.Select(Q))
            : stageAll ? "add -A"
            : stageTracked ? "add -u"
            : null;
        if (addArgs is null) return (null, null);

        var (addExit, addTimedOut, _, addErr, _) = await GitCli.RunAsync(repoDir, addArgs, 30);
        if (addTimedOut) return ($"git {addArgs} timed out.", $"git {addArgs}");
        return addExit == 0 ? (null, null) : ($"git {addArgs} failed: {addErr.Trim()}", $"git {addArgs}");
    }

    private async Task<GitCommitResult> CommitWithMessageAsync(string repoDir, string? message, bool allowEmpty, bool amend)
    {
        // A null message is only for amend: keep the commit's own message (--no-edit).
        var msgFile = Path.Combine(Path.GetTempPath(), $"{_options.TempFilePrefix}-commit-{Guid.NewGuid():N}.txt");
        if (message is not null) await File.WriteAllTextAsync(msgFile, message);

        try
        {
            var messageArg = message is null ? "--no-edit" : $"-F \"{msgFile}\"";
            var commitArgs = $"commit{(amend ? " --amend" : string.Empty)} {messageArg}" + (allowEmpty ? " --allow-empty" : "");
            var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir, commitArgs, 45);

            if (timedOut) return new GitCommitResult { Error = "git commit timed out." };
            if (exitCode != 0)
                return new GitCommitResult
                {
                    Error = $"git commit failed: {stderr.Trim()}",
                    Output = ProcessRunner.Truncate(stdout + "\n" + stderr, 2000),
                };

            var (_, _, hash, _, _)      = await GitCli.RunAsync(repoDir, "rev-parse HEAD", 20);
            var (_, _, shortHash, _, _) = await GitCli.RunAsync(repoDir, "rev-parse --short HEAD", 20);
            var (_, _, branch, _, _)    = await GitCli.RunAsync(repoDir, "rev-parse --abbrev-ref HEAD", 20);

            return new GitCommitResult
            {
                RepoDir = repoDir, Committed = true, Amended = amend, Hash = hash.Trim(), ShortHash = shortHash.Trim(),
                Branch = branch.Trim(), Output = ProcessRunner.Truncate(stdout.Trim(), 2000),
            };
        }
        finally { try { File.Delete(msgFile); } catch { } }
    }

    // ── branches ─────────────────────────────────────────────────────────────
    public async Task<GitBranchWriteResult> CreateBranchAsync(string name, bool checkout, string? startPoint, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(name)) return new GitBranchWriteResult { Error = "A branch name is required." };
        if (LooksLikeFlag(name)) return new GitBranchWriteResult { Error = $"'{name}' is not a branch name." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBranchWriteResult.FromError(error.Message);

        var sp = string.IsNullOrWhiteSpace(startPoint) ? "" : $" {Q(startPoint!)}";
        var args = checkout ? $"checkout -b {Q(name)}{sp}" : $"branch {Q(name)}{sp}";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 30);
        if (timedOut) return new GitBranchWriteResult { Error = "git branch creation timed out." };
        if (exitCode != 0)
            return new GitBranchWriteResult { Error = $"Failed to create branch: {stderr.Trim()}", Command = $"git {args}" };

        var (_, _, current, _, _) = await GitCli.RunAsync(repoDir!, "rev-parse --abbrev-ref HEAD", 20);

        return new GitBranchWriteResult
        {
            RepoDir = repoDir, Branch = name, CheckedOut = checkout, CurrentBranch = current.Trim(),
            StartPoint = startPoint, Command = $"git {args}", Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 1000),
        };
    }

    public async Task<GitBranchWriteResult> DeleteBranchAsync(string name, bool force, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(name)) return new GitBranchWriteResult { Error = "A branch name is required." };
        if (LooksLikeFlag(name)) return new GitBranchWriteResult { Error = $"'{name}' is not a branch name." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBranchWriteResult.FromError(error.Message);

        var args = $"branch {(force ? "-D" : "-d")} {Q(name)}";
        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 30);
        if (exitCode != 0)
            return new GitBranchWriteResult
            {
                Error = $"Could not delete '{name}': {stderr.Trim()}",
                Hint = force ? null : "The branch may hold unmerged commits; pass force=true to delete it anyway.",
                Command = $"git {args}",
            };

        return new GitBranchWriteResult
        {
            RepoDir = repoDir, Deleted = name, Force = force, Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 1000),
        };
    }

    public async Task<GitBranchWriteResult> RenameBranchAsync(string from, string name, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(name)) return new GitBranchWriteResult { Error = "The new branch name is required." };
        if (LooksLikeFlag(name) || (from is not null && LooksLikeFlag(from)))
            return new GitBranchWriteResult { Error = "Branch names never start with '-'." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBranchWriteResult.FromError(error.Message);

        var args = string.IsNullOrWhiteSpace(from) ? $"branch -m {Q(name)}" : $"branch -m {Q(from)} {Q(name)}";
        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 30);
        if (exitCode != 0) return new GitBranchWriteResult { Error = $"git branch -m failed: {stderr.Trim()}", Command = $"git {args}" };

        return new GitBranchWriteResult
        {
            RepoDir = repoDir,
            From = string.IsNullOrWhiteSpace(from) ? null : from,
            To = name,
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 1000),
        };
    }

    public async Task<GitBranchWriteResult> CheckoutAsync(string reference, bool create, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(reference)) return new GitBranchWriteResult { Error = "A branch, tag or commit is required." };
        if (LooksLikeFlag(reference)) return new GitBranchWriteResult { Error = $"'{reference}' is not a revision." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBranchWriteResult.FromError(error.Message);

        var args = create ? $"switch -c {Q(reference)}" : $"switch {Q(reference)}";
        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 60);

        // git switch only exists on recent clients; fall back to checkout when it is not understood.
        if (exitCode != 0 &&
            (stderr.Contains("not a git command", StringComparison.OrdinalIgnoreCase) ||
             stderr.Contains("unknown option", StringComparison.OrdinalIgnoreCase)))
        {
            var fallback = create ? $"checkout -b {Q(reference)}" : $"checkout {Q(reference)}";
            var (fallbackExit, _, fallbackOut, fallbackErr, _) = await GitCli.RunAsync(repoDir!, fallback, 60);
            if (fallbackExit != 0)
                return new GitBranchWriteResult { Error = $"git checkout {reference} failed: {fallbackErr.Trim()}" };
            return new GitBranchWriteResult
            {
                RepoDir = repoDir, Current = reference, Created = create,
                Output = ProcessRunner.Truncate((fallbackOut + fallbackErr).Trim(), 2000),
            };
        }

        if (exitCode != 0) return new GitBranchWriteResult { Error = $"git switch {reference} failed: {stderr.Trim()}" };

        var (_, _, current, _, _) = await GitCli.RunAsync(repoDir!, "rev-parse --abbrev-ref HEAD", 20);
        return new GitBranchWriteResult
        {
            RepoDir = repoDir, Current = current.Trim(), Created = create,
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 2000),
        };
    }

    // ── merge / rebase / cherry-pick / revert ────────────────────────────────
    public async Task<GitMergeResult> MergeAsync(string branch, string strategy, string? message, bool abort, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitMergeResult.FromError(error.Message);

        if (abort)
        {
            var (abortExit, _, abortOut, abortErr, _) = await GitCli.RunAsync(repoDir!, "merge --abort", 60);
            if (abortExit != 0) return new GitMergeResult { Error = $"git merge --abort failed: {abortErr.Trim()}" };
            return new GitMergeResult
            {
                RepoDir = repoDir, Aborted = true, Output = ProcessRunner.Truncate((abortOut + abortErr).Trim(), 2000),
            };
        }

        if (string.IsNullOrWhiteSpace(branch)) return new GitMergeResult { Error = "A branch or revision to merge is required." };
        if (LooksLikeFlag(branch)) return new GitMergeResult { Error = $"'{branch}' is not a revision." };

        var flag = (strategy ?? "default").Trim().ToLowerInvariant() switch
        {
            "default" or "" => "",
            "no-ff" or "noff" => " --no-ff",
            "ff-only" or "ffonly" => " --ff-only",
            "squash" => " --squash",
            _ => null,
        };

        if (flag is null) return new GitMergeResult { Error = $"Unknown strategy '{strategy}'. Use default, no-ff, ff-only or squash." };

        var args = "merge" + flag;
        if (!string.IsNullOrWhiteSpace(message)) args += $" -m {Q(message!)}";
        args += $" {Q(branch)}";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 120);
        if (timedOut) return new GitMergeResult { Error = "git merge timed out." };

        var conflicts = await UnmergedPathsAsync(repoDir!);
        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000);

        if (exitCode != 0)
            return new GitMergeResult
            {
                Merged = false,
                Command = $"git {args}",
                Conflicts = conflicts,
                Error = conflicts.Count > 0
                    ? $"Merge stopped with {conflicts.Count} conflict(s). Resolve them and commit, or call git_merge with abort=true."
                    : $"git merge failed: {stderr.Trim()}",
                Output = output,
            };

        var squashed = flag.Contains("--squash");
        return new GitMergeResult
        {
            Merged = true,
            Branch = branch,
            Strategy = strategy ?? "default",
            Squashed = squashed,
            Note = squashed ? "Squash merge: the changes are staged but not committed — commit them yourself." : null,
            Command = $"git {args}",
            Output = output,
        };
    }

    public async Task<GitRebaseResult> RebaseAsync(string? onto, string action, string plan, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitRebaseResult.FromError(error.Message);

        var verb = (action ?? "start").Trim().ToLowerInvariant();
        if (verb == "plan") return await RebasePlanAsync(repoDir!, onto, plan);

        var args = verb switch
        {
            "start" => string.IsNullOrWhiteSpace(onto) ? null : $"rebase {Q(onto!)}",
            "continue" => "rebase --continue",
            "abort" => "rebase --abort",
            "skip" => "rebase --skip",
            _ => null,
        };

        if (args is null)
            return new GitRebaseResult
            {
                Error = verb == "start"
                    ? "A revision to rebase onto is required."
                    : $"Unknown action '{action}'. Use start, continue, abort, skip or plan.",
            };

        // An in-progress rebase reopens the commit message editor on continue/skip; without a
        // definitive editor the child would wait on a terminal that is not there.
        var env = verb is "continue" or "skip"
            ? new Dictionary<string, string> { ["GIT_EDITOR"] = "true" }
            : null;

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 180, env);
        if (timedOut) return new GitRebaseResult { Error = "git rebase timed out (resolve conflicts, then action=continue)." };

        var conflicts = await UnmergedPathsAsync(repoDir!);
        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000);

        if (exitCode != 0)
            return new GitRebaseResult
            {
                Rebased = false,
                Action = verb,
                Command = $"git {args}",
                Conflicts = conflicts,
                Error = conflicts.Count > 0
                    ? $"Rebase stopped with {conflicts.Count} conflict(s). Resolve them with git_conflicts, then call action=continue; or action=abort."
                    : $"git {args} failed: {stderr.Trim()}",
                Output = output,
            };

        var (_, _, branch, _, _) = await GitCli.RunAsync(repoDir!, "rev-parse --abbrev-ref HEAD", 20);
        return new GitRebaseResult
        {
            Rebased = true, Action = verb, Onto = onto, Branch = branch.Trim(), Command = $"git {args}", Output = output,
        };
    }

    /// <summary>
    /// A non-interactive <c>rebase -i</c>: the todo list is written by this call and handed to git
    /// through GIT_SEQUENCE_EDITOR, so the order and the action of every commit are explicit data
    /// rather than an editor session. No editor is ever opened.
    /// </summary>
    private async Task<GitRebaseResult> RebasePlanAsync(string repoDir, string? onto, string plan)
    {
        if (string.IsNullOrWhiteSpace(onto))
            return new GitRebaseResult { Error = "A base revision is required for a plan: the commit BEFORE the first one in the plan (e.g. HEAD~4 or main)." };
        if (LooksLikeFlag(onto)) return new GitRebaseResult { Error = $"'{onto}' is not a revision." };
        if (string.IsNullOrWhiteSpace(plan)) return new GitRebaseResult { Error = "A plan is required: [{ \"commit\": \"abc123\", \"action\": \"pick\" }, …]." };

        List<RebaseStep>? steps;
        try
        {
            steps = System.Text.Json.JsonSerializer.Deserialize<List<RebaseStep>>(plan,
                new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (System.Text.Json.JsonException ex)
        {
            return new GitRebaseResult
            {
                Error = $"The plan is not valid JSON: {ex.Message}",
                Expected = "[{ \"commit\": \"hash\", \"action\": \"pick|reword|squash|fixup|drop\", \"message\": \"…\" }]",
            };
        }

        if (steps is not { Count: > 0 })
            return new GitRebaseResult { Error = "The plan is empty: give at least one step." };

        var todo = new System.Text.StringBuilder();
        var tempFiles = new List<string>();

        try
        {
            for (var i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                var sha = step.Commit?.Trim();
                if (string.IsNullOrWhiteSpace(sha) || LooksLikeFlag(sha))
                    return new GitRebaseResult { Error = $"Step {i + 1}: 'commit' must be a hash or revision.", Step = i + 1 };

                var verb = (step.Action ?? "pick").Trim().ToLowerInvariant();
                switch (verb)
                {
                    case "pick":
                        todo.AppendLine($"pick {sha}");
                        break;

                    case "drop":
                        todo.AppendLine($"drop {sha}");
                        break;

                    case "reword":
                        if (string.IsNullOrWhiteSpace(step.Message))
                            return new GitRebaseResult { Error = $"Step {i + 1}: reword needs a message.", Step = i + 1, Action = verb };
                        todo.AppendLine($"pick {sha}");
                        todo.AppendLine(ExecCommitMessage(repoDir, step.Message!, tempFiles));
                        break;

                    case "squash":
                    case "fixup":
                        // Deterministic fold: no editor. The previous commit's message survives
                        // unless this step carries its own.
                        todo.AppendLine($"fixup {sha}");
                        if (!string.IsNullOrWhiteSpace(step.Message))
                            todo.AppendLine(ExecCommitMessage(repoDir, step.Message!, tempFiles));
                        break;

                    default:
                        return new GitRebaseResult
                        {
                            Error = $"Step {i + 1}: unknown action '{step.Action}'. Use pick, reword, squash, fixup or drop.",
                            Step = i + 1,
                        };
                }
            }

            var todoFile = Path.Combine(Path.GetTempPath(), $"{_options.TempFilePrefix}-todo-{Guid.NewGuid():N}.txt");
            tempFiles.Add(todoFile);
            await File.WriteAllTextAsync(todoFile, todo.ToString());

            // git runs "$GIT_SEQUENCE_EDITOR <todoPath>" through sh, so a plain `cp` copies our
            // prepared list over the one git generated — on Windows, macOS and Linux alike.
            var forward = Path.GetFullPath(todoFile).Replace('\\', '/');
            var environment = new Dictionary<string, string>
            {
                ["GIT_SEQUENCE_EDITOR"] = $"cp \"{forward}\"",
                ["GIT_EDITOR"] = "true",
            };

            var args = $"rebase -i {Q(onto)}";
            var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir, args, 240, environment);
            if (timedOut) return new GitRebaseResult { Error = "git rebase -i timed out (resolve conflicts, then action=continue)." };

            var conflicts = await UnmergedPathsAsync(repoDir);
            var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000);

            if (exitCode != 0)
                return new GitRebaseResult
                {
                    Rebased = false,
                    Action = "plan",
                    Command = $"git {args}",
                    Plan = steps.Select((s, i) => new GitRebaseStepRow(i + 1, s.Commit, s.Action)).ToList(),
                    Conflicts = conflicts,
                    Error = conflicts.Count > 0
                        ? $"The plan stopped with {conflicts.Count} conflict(s). Resolve them with git_conflicts, then call action=continue; or action=abort."
                        : $"git rebase -i failed: {stderr.Trim()}",
                    Output = output,
                };

            var (_, _, branch, _, _) = await GitCli.RunAsync(repoDir, "rev-parse --abbrev-ref HEAD", 20);
            var (_, _, head, _, _) = await GitCli.RunAsync(repoDir, "rev-parse --short HEAD", 20);
            var (_, _, subjects, _, _) = await GitCli.RunAsync(repoDir, "log -n 15 --pretty=%h %s", 20);

            return new GitRebaseResult
            {
                Rebased = true,
                Action = "plan",
                Onto = onto,
                Branch = branch.Trim(),
                Head = head.Trim(),
                Steps = steps.Count,
                Dropped = steps.Count(s => string.Equals(s.Action, "drop", StringComparison.OrdinalIgnoreCase)),
                Command = $"git {args}",
                History = subjects.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList(),
                Output = output,
            };
        }
        finally
        {
            foreach (var file in tempFiles) { try { File.Delete(file); } catch { /* best effort */ } }
        }
    }

    /// <summary>`exec git commit --amend -F "…"` for one prepared message file.</summary>
    private string ExecCommitMessage(string repoDir, string message, List<string> tempFiles)
    {
        var file = Path.Combine(Path.GetTempPath(), $"{_options.TempFilePrefix}-msg-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, message);
        tempFiles.Add(file);
        var forward = Path.GetFullPath(file).Replace('\\', '/');
        return $"exec git commit --amend -F \"{forward}\"";
    }

    /// <summary>One step of a rebase plan; the JSON shape of <c>git_rebase</c> action=plan.</summary>
    public sealed class RebaseStep
    {
        public string? Commit { get; set; }
        public string? Action { get; set; }
        public string? Message { get; set; }
    }

    public async Task<GitCherryPickResult> CherryPickAsync(string[] commits, string action, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitCherryPickResult.FromError(error.Message);

        var verb = (action ?? "apply").Trim().ToLowerInvariant();
        string? args;
        if (verb is "continue" or "abort" or "skip")
            args = $"cherry-pick --{verb}";
        else if (commits is { Length: > 0 })
        {
            if (commits.Any(LooksLikeFlag)) return new GitCherryPickResult { Error = "A commit is a hash or ref; it never starts with '-'." };
            args = "cherry-pick " + string.Join(" ", commits.Select(Q));
        }
        else return new GitCherryPickResult { Error = "Pass one or more commits, or action=continue|abort|skip." };

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 180);
        if (timedOut) return new GitCherryPickResult { Error = "git cherry-pick timed out." };

        var conflicts = await UnmergedPathsAsync(repoDir!);
        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000);

        if (exitCode != 0)
            return new GitCherryPickResult
            {
                Picked = false,
                Action = verb,
                Conflicts = conflicts,
                Error = conflicts.Count > 0
                    ? $"Cherry-pick stopped with {conflicts.Count} conflict(s). Resolve them and call action=continue, or action=abort."
                    : $"git cherry-pick failed: {stderr.Trim()}",
                Output = output,
            };

        return new GitCherryPickResult { Picked = true, Action = verb, Commits = [.. commits], Output = output };
    }

    public async Task<GitRevertResult> RevertAsync(string[] commits, string? repoPath)
    {
        if (commits is not { Length: > 0 }) return new GitRevertResult { Error = "One or more commits to revert are required." };
        if (commits.Any(LooksLikeFlag)) return new GitRevertResult { Error = "A commit is a hash or ref; it never starts with '-'." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitRevertResult.FromError(error.Message);

        var args = "revert --no-edit " + string.Join(" ", commits.Select(Q));
        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 180);
        if (timedOut) return new GitRevertResult { Error = "git revert timed out." };

        var conflicts = await UnmergedPathsAsync(repoDir!);
        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000);

        if (exitCode != 0)
            return new GitRevertResult
            {
                Reverted = false,
                Conflicts = conflicts,
                Error = conflicts.Count > 0
                    ? $"Revert stopped with {conflicts.Count} conflict(s); resolve them and commit, or run 'git revert --abort' via git_run."
                    : $"git revert failed: {stderr.Trim()}",
                Output = output,
            };

        return new GitRevertResult { Reverted = true, Commits = [.. commits], Output = output };
    }

    public async Task<GitResetResult> ResetAsync(string target, string mode, bool confirm, string? repoPath)
    {
        if (string.IsNullOrWhiteSpace(target)) return new GitResetResult { Error = "A revision to reset to is required." };
        if (LooksLikeFlag(target)) return new GitResetResult { Error = $"'{target}' is not a revision." };

        var how = (mode ?? "mixed").Trim().ToLowerInvariant();
        if (how is not ("soft" or "mixed" or "hard")) return new GitResetResult { Error = "mode must be soft, mixed or hard." };

        if (how == "hard" && !confirm)
            return new GitResetResult { Error = "A hard reset discards every uncommitted change. Pass confirm=true to proceed.", Target = target, Mode = how };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitResetResult.FromError(error.Message);

        var args = $"reset --{how} {Q(target)}";
        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 60);
        if (exitCode != 0) return new GitResetResult { Error = $"git reset failed: {stderr.Trim()}", Command = $"git {args}" };

        var (_, _, head, _, _) = await GitCli.RunAsync(repoDir!, "rev-parse --short HEAD", 20);
        return new GitResetResult
        {
            RepoDir = repoDir,
            Mode = how,
            Target = target,
            Head = head.Trim(),
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 2000),
            Note = how switch
            {
                "soft" => "Changes from the discarded commits are staged.",
                "mixed" => "Changes from the discarded commits are left in the working tree, unstaged.",
                _ => "Working tree and index were reset: uncommitted work is gone.",
            },
        };
    }

    // ── stash / tags / remotes / sync ────────────────────────────────────────
    public async Task<GitStashResult> StashAsync(string action, string? message, string? name, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitStashResult.FromError(error.Message);

        var verb = (action ?? "push").Trim().ToLowerInvariant();
        var reference = string.IsNullOrWhiteSpace(name) ? "" : $" {Q(name!)}";

        var args = verb switch
        {
            "push" or "save" => "stash push" + (string.IsNullOrWhiteSpace(message) ? "" : $" -m {Q(message!)}"),
            "list" => "stash list",
            "pop" => "stash pop" + reference,
            "apply" => "stash apply" + reference,
            "drop" => "stash drop" + reference,
            "show" => "stash show -p" + reference,
            "clear" => "stash clear",
            _ => null,
        };

        if (args is null)
            return new GitStashResult { Error = $"Unknown action '{action}'. Use push, list, pop, apply, drop, show or clear." };

        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 60);
        if (exitCode != 0) return new GitStashResult { Error = $"git {args} failed: {stderr.Trim()}", Command = $"git {args}" };

        var (_, _, list, _, _) = await GitCli.RunAsync(repoDir!, "stash list", 20);
        return new GitStashResult
        {
            Action = verb,
            Command = $"git {args}",
            Entries = list.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToList(),
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 12_000),
        };
    }

    public async Task<GitTagResult> TagAsync(string action, string? name, string? message, string? reference, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitTagResult.FromError(error.Message);

        var verb = (action ?? "list").Trim().ToLowerInvariant();

        if (verb == "list")
        {
            const string fmt = "--format=%(refname:short)%1f%(objectname:short)%1f%(creatordate:short)%1f%(subject)";
            var (listExit, _, listOut, listErr, _) = await GitCli.RunAsync(repoDir!, $"tag -l {fmt}", 20);
            if (listExit != 0) return new GitTagResult { Error = $"git tag failed: {listErr.Trim()}" };

            var tags = new List<GitTagEntry>();
            foreach (var raw in listOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var fields = raw.TrimEnd('\r').Split(UnitSep);
                if (fields.Length < 4) continue;
                tags.Add(new GitTagEntry(fields[0], fields[1], fields[2], fields[3]));
            }

            return new GitTagResult { RepoDir = repoDir, Count = tags.Count, Tags = tags };
        }

        if (string.IsNullOrWhiteSpace(name)) return new GitTagResult { Error = "A tag name is required." };
        if (LooksLikeFlag(name)) return new GitTagResult { Error = $"'{name}' is not a tag name." };

        var target = string.IsNullOrWhiteSpace(reference) ? "" : $" {Q(reference!)}";
        var args = verb switch
        {
            "create" or "add" => string.IsNullOrWhiteSpace(message)
                ? $"tag {Q(name!)}{target}"
                : $"tag -a {Q(name!)} -m {Q(message!)}{target}",
            "delete" or "remove" => $"tag -d {Q(name!)}",
            _ => null,
        };

        if (args is null) return new GitTagResult { Error = $"Unknown action '{action}'. Use list, create or delete." };

        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 30);
        if (exitCode != 0) return new GitTagResult { Error = $"git {args} failed: {stderr.Trim()}", Command = $"git {args}" };

        return new GitTagResult
        {
            RepoDir = repoDir, Action = verb, Tag = name, Command = $"git {args}",
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 2000),
        };
    }

    public async Task<GitResult> RemoteAsync(string action, string? name, string? url, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitRemoteWriteResult.FromError(error.Message);

        var verb = (action ?? "list").Trim().ToLowerInvariant();
        if (verb == "list") return await RemotesAsync(repoDir);

        if (string.IsNullOrWhiteSpace(name)) return new GitRemoteWriteResult { Error = "A remote name is required (e.g. 'origin')." };
        if (LooksLikeFlag(name)) return new GitRemoteWriteResult { Error = $"'{name}' is not a remote name." };

        var args = verb switch
        {
            "add" => string.IsNullOrWhiteSpace(url) ? null : $"remote add {Q(name!)} {Q(url!)}",
            "remove" or "rm" => $"remote remove {Q(name!)}",
            "set-url" => string.IsNullOrWhiteSpace(url) ? null : $"remote set-url {Q(name!)} {Q(url!)}",
            _ => null,
        };

        if (args is null)
            return new GitRemoteWriteResult
            {
                Error = verb is "add" or "set-url"
                    ? "A url is required for this action."
                    : $"Unknown action '{action}'. Use list, add, remove or set-url.",
            };

        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 30);
        if (exitCode != 0) return new GitRemoteWriteResult { Error = $"git {args} failed: {stderr.Trim()}" };

        return new GitRemoteWriteResult
        {
            RepoDir = repoDir, Action = verb, Remote = name, Command = $"git {args}",
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 2000),
        };
    }

    public async Task<GitSyncResult> SyncAsync(string action, string? remote, string? branch, bool tags, bool force, bool confirm, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitSyncResult.FromError(error.Message);

        var verb = (action ?? "fetch").Trim().ToLowerInvariant();
        if (verb is not ("fetch" or "pull" or "push"))
            return new GitSyncResult { Error = "action must be fetch, pull or push." };
        if (force && !confirm)
            return new GitSyncResult { Error = "A force push rewrites published history. Pass confirm=true to proceed.", Action = verb };
        if (force && verb != "push")
            return new GitSyncResult { Error = "force only applies to push." };

        var args = verb;
        if (!string.IsNullOrWhiteSpace(remote)) args += $" {Q(remote!)}";
        if (verb is "pull" or "push" && !string.IsNullOrWhiteSpace(branch)) args += $" {Q(branch!)}";
        if (verb == "push" && tags) args += " --tags";
        if (verb == "push" && force) args += " --force-with-lease";

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 180);
        if (timedOut) return new GitSyncResult { Error = $"git {args} timed out (network?).", Command = $"git {args}" };

        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 8000);
        if (exitCode != 0)
            return new GitSyncResult
            {
                Succeeded = false,
                Action = verb,
                Command = $"git {args}",
                Error = $"git {args} failed: {stderr.Trim()}",
                Output = output,
            };

        return new GitSyncResult
        {
            RepoDir = repoDir, Succeeded = true, Action = verb, Remote = remote, Branch = branch,
            Forced = force, Command = $"git {args}", Output = output,
        };
    }

    // ── worktrees ─────────────────────────────────────────────────────────────
    /// <summary>List/add/remove worktrees; the porcelain list output is parsed into structured rows.</summary>
    public async Task<GitWorktreeResult> WorktreeAsync(string action, string? path, string? branch, bool newBranch, bool force, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitWorktreeResult.FromError(error.Message);

        var verb = (action ?? "list").Trim().ToLowerInvariant();

        if (verb is "list" or "prune")
        {
            var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, $"worktree {verb} --porcelain", 30);
            if (exitCode != 0) return new GitWorktreeResult { Error = $"git worktree {verb} failed: {stderr.Trim()}" };

            if (verb == "prune")
                return new GitWorktreeResult
                {
                    RepoDir = repoDir, Action = verb, Pruned = true, Output = ProcessRunner.Truncate(stdout.Trim(), 2000),
                };

            var worktrees = ParseWorktrees(stdout);
            return new GitWorktreeResult { RepoDir = repoDir, Count = worktrees.Count, Worktrees = worktrees };
        }

        if (verb == "add")
        {
            if (string.IsNullOrWhiteSpace(path)) return new GitWorktreeResult { Error = "A target path for the new worktree is required." };
            if (LooksLikeFlag(path)) return new GitWorktreeResult { Error = $"'{path}' is not a path." };

            var args = "worktree add";
            if (!string.IsNullOrWhiteSpace(branch))
            {
                if (LooksLikeFlag(branch)) return new GitWorktreeResult { Error = $"'{branch}' is not a branch name." };
                args += newBranch ? $" -b {Q(branch!)}" : $" {Q(branch!)}";
            }
            args += $" {Q(path!)}";

            var (addExit, _, addOut, addErr, _) = await GitCli.RunAsync(repoDir!, args, 60);
            if (addExit != 0)
                return new GitWorktreeResult { Error = $"git {args} failed: {addErr.Trim()}", Command = $"git {args}" };

            return new GitWorktreeResult
            {
                RepoDir = repoDir, Added = true, Path = path, Branch = branch, NewBranch = newBranch,
                Command = $"git {args}", Output = ProcessRunner.Truncate((addOut + addErr).Trim(), 2000),
            };
        }

        if (verb == "remove")
        {
            if (string.IsNullOrWhiteSpace(path)) return new GitWorktreeResult { Error = "The worktree path to remove is required." };
            if (LooksLikeFlag(path)) return new GitWorktreeResult { Error = $"'{path}' is not a path." };

            var args = $"worktree remove {Q(path!)}{(force ? " --force" : "")}";
            var (rmExit, _, rmOut, rmErr, _) = await GitCli.RunAsync(repoDir!, args, 60);
            if (rmExit != 0)
                return new GitWorktreeResult
                {
                    Error = $"git {args} failed: {rmErr.Trim()}",
                    Hint = force ? null : "The worktree may hold uncommitted changes; pass force=true to remove it anyway.",
                    Command = $"git {args}",
                };

            return new GitWorktreeResult
            {
                RepoDir = repoDir, Removed = true, Path = path, Force = force,
                Command = $"git {args}", Output = ProcessRunner.Truncate((rmOut + rmErr).Trim(), 2000),
            };
        }

        return new GitWorktreeResult { Error = $"Unknown action '{action}'. Use list, add, remove or prune." };
    }

    /// <summary>Parses <c>git worktree list --porcelain</c> into one row per worktree.</summary>
    private static List<GitWorktreeInfo> ParseWorktrees(string porcelain)
    {
        var worktrees = new List<GitWorktreeInfo>();
        string? path = null, branch = null, head = null;
        var detached = false;

        void Flush()
        {
            if (path is not null)
                worktrees.Add(new GitWorktreeInfo(path, detached ? null : branch, head, detached));
            path = branch = head = null;
            detached = false;
        }

        foreach (var raw in porcelain.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) { Flush(); continue; }
            if (line.StartsWith("worktree ", StringComparison.Ordinal)) path = line[9..];
            else if (line.StartsWith("branch ", StringComparison.Ordinal)) branch = line[7..];
            else if (line.StartsWith("HEAD ", StringComparison.Ordinal)) head = line[5..];
            else if (line == "detached") detached = true;
        }
        Flush();
        return worktrees;
    }

    // ── bisect ────────────────────────────────────────────────────────────────
    public async Task<GitBisectResult> BisectAsync(string action, string? bad, string? good, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitBisectResult.FromError(error.Message);

        var verb = (action ?? "log").Trim().ToLowerInvariant();
        if (bad is { } b && LooksLikeFlag(b)) return new GitBisectResult { Error = $"'{bad}' is not a revision." };
        if (good is { } g && LooksLikeFlag(g)) return new GitBisectResult { Error = $"'{good}' is not a revision." };

        string? args = verb switch
        {
            "start" => "bisect start" +
                       (string.IsNullOrWhiteSpace(bad) ? "" : $" {Q(bad!)}") +
                       (string.IsNullOrWhiteSpace(good) ? "" : $" {Q(good!)}"),
            "good" => "bisect good" + (string.IsNullOrWhiteSpace(good) ? "" : $" {Q(good!)}"),
            "bad" => "bisect bad" + (string.IsNullOrWhiteSpace(bad) ? "" : $" {Q(bad!)}"),
            "skip" => "bisect skip",
            "reset" => "bisect reset",
            "log" => "bisect log",
            "view" => "bisect view",
            _ => null,
        };

        if (args is null)
            return new GitBisectResult { Error = $"Unknown action '{action}'. Use start, good, bad, skip, log, view or reset." };

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 60);
        if (timedOut) return new GitBisectResult { Error = $"git {args} timed out." };

        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000);
        if (exitCode != 0)
            return new GitBisectResult
            {
                Succeeded = false, Action = verb, Command = $"git {args}",
                Error = $"git {args} failed: {stderr.Trim()}", Output = output,
            };

        // When marking a commit finishes the bisection, git says "X is the first bad commit".
        var finished = verb is "good" or "bad" or "skip" &&
                       (stdout + stderr).Contains("first bad commit", StringComparison.OrdinalIgnoreCase);

        return new GitBisectResult
        {
            RepoDir = repoDir, Succeeded = true, Action = verb, Command = $"git {args}", Finished = finished, Output = output,
            Note = finished ? "The bisection is complete; call git_bisect with action=reset to leave the bisecting state." : null,
        };
    }

    // ── submodules ────────────────────────────────────────────────────────────
    public async Task<GitSubmoduleResult> SubmoduleAsync(string action, string? repoPath)
    {
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitSubmoduleResult.FromError(error.Message);

        var verb = (action ?? "status").Trim().ToLowerInvariant();
        var args = verb switch
        {
            "status" => "submodule status",
            "update" => "submodule update --init --recursive",
            "init" => "submodule init",
            "sync" => "submodule sync",
            "deinit" => "submodule deinit --all",
            _ => "",
        };
        if (args.Length == 0)
            return new GitSubmoduleResult { Error = $"Unknown action '{action}'. Use status, update, init, sync or deinit." };

        var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 120);
        if (timedOut) return new GitSubmoduleResult { Error = $"git {args} timed out (network for update/sync?)." };

        var output = ProcessRunner.Truncate((stdout + stderr).Trim(), 12_000);
        if (exitCode != 0)
            return new GitSubmoduleResult
            {
                Succeeded = false, Action = verb, Command = $"git {args}",
                Error = $"git {args} failed: {stderr.Trim()}", Output = output,
            };

        var submodules = new List<GitSubmoduleInfo>();
        if (verb == "status")
        {
            foreach (var raw in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.TrimEnd('\r');
                if (line.Length < 2) continue;
                var state = line[0] switch
                {
                    ' ' => "clean",
                    '+' => "uninitialized",
                    '-' => "not-initialized",
                    'U' => "merge-conflict",
                    _ => "other",
                };
                var content = line.TrimStart();
                var space = content.IndexOf(' ');
                if (space < 0) continue;
                submodules.Add(new GitSubmoduleInfo(content[..space], content[(space + 1)..], state));
            }
        }

        return new GitSubmoduleResult
        {
            RepoDir = repoDir, Succeeded = true, Action = verb, Command = $"git {args}",
            Count = submodules.Count, Submodules = submodules, Output = output,
        };
    }

    // ── escape hatch ─────────────────────────────────────────────────────────
    public async Task<GitRunResult> RunAsync(string args, string? repoPath, int timeoutSeconds)
    {
        if (string.IsNullOrWhiteSpace(args)) return new GitRunResult { Error = "Provide git arguments, e.g. 'log --oneline' or 'reflog'." };

        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitRunResult.FromError(error.Message);

        if (timeoutSeconds < 1) timeoutSeconds = 1;
        if (timeoutSeconds > 900) timeoutSeconds = 900;

        var (exitCode, timedOut, stdout, stderr, elapsed) = await GitCli.RunAsync(repoDir!, args, timeoutSeconds);
        if (timedOut) return new GitRunResult { Error = $"git {args} timed out after {timeoutSeconds}s.", Command = $"git {args}" };

        return new GitRunResult
        {
            RepoDir = repoDir,
            Command = $"git {args}",
            ExitCode = exitCode,
            Succeeded = exitCode == 0,
            ElapsedMs = (int)elapsed.TotalMilliseconds,
            Stdout = ProcessRunner.Truncate(stdout, 24_000),
            Stderr = ProcessRunner.Truncate(stderr, 8000),
        };
    }

    // ── plumbing ─────────────────────────────────────────────────────────────
    private Task<(string? repoDir, GitError? error)> ResolveAsync(string? repoPath) =>
        GitCli.ResolveRepoAsync(repoPath, _workspace.LoadedSolutionPath);

    private static async Task<int> CountAsync(string repoDir, string reference)
    {
        var (exitCode, _, stdout, _, _) = await GitCli.RunAsync(repoDir, $"rev-list --count {reference}", 20);
        return exitCode == 0 && int.TryParse(stdout.Trim(), out var count) ? count : 0;
    }

    // ── conflicts ────────────────────────────────────────────────────────────
    public async Task<GitConflictsResult> ConflictsAsync(string action, string? path, string strategy, int? hunkIndex,
        string? content, bool stage, string? repoPath)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitConflictsResult.FromError(error.Message);

        if (verb == "list")
        {
            var files = new List<GitConflictFileInfo>();
            foreach (var relative in await UnmergedFileListAsync(repoDir!))
                files.Add(Summarize(await ParseConflictFileAsync(repoDir!, relative)));

            return new GitConflictListResult
            {
                RepoDir = repoDir,
                Operation = await OperationInProgressAsync(repoDir!),
                ConflictCount = files.Count,
                Files = files,
                Note = files.Count == 0
                    ? "No conflicted files: there is no merge, rebase, cherry-pick or revert waiting for a resolution."
                    : "Resolve a whole file or one hunk with action=resolve, then commit (merge) or action=continue (rebase/cherry-pick).",
            };
        }

        if (verb == "show")
        {
            if (string.IsNullOrWhiteSpace(path)) return new GitConflictsResult { Error = "A file path is required for show." };
            var (full, relative, pathError) = ResolveInsideRepo(repoDir!, path!);
            if (pathError is not null) return pathError;
            if (!File.Exists(full)) return new GitConflictsResult { Error = $"File not found in the working tree: {relative}", Path = relative };

            var parsed = await ParseConflictFileAsync(repoDir!, relative);
            return new GitConflictShowResult
            {
                RepoDir = repoDir,
                Path = relative,
                Binary = parsed.Binary,
                TooLarge = parsed.TooLarge,
                LineCount = parsed.LineCount,
                ConflictCount = parsed.Hunks.Count,
                Hunks = parsed.Hunks.Select(hunk => new GitConflictHunk(
                    hunk.Index,
                    hunk.StartLine,
                    hunk.EndLine,
                    hunk.OursLabel,
                    hunk.BaseLabel,
                    hunk.TheirsLabel,
                    hunk.OursLineCount,
                    hunk.BaseLineCount,
                    hunk.TheirsLineCount,
                    ProcessRunner.Truncate(string.Join("\n", hunk.Ours), 6000),
                    ProcessRunner.Truncate(string.Join("\n", hunk.Base), 6000),
                    ProcessRunner.Truncate(string.Join("\n", hunk.Theirs), 6000),
                    ProcessRunner.Truncate(ConflictModel.Render(hunk), 12_000))).ToList(),
            };
        }

        if (verb != "resolve")
            return new GitConflictsResult { Error = $"Unknown action '{action}'. Use list, show or resolve." };

        if (string.IsNullOrWhiteSpace(path)) return new GitConflictsResult { Error = "A file path is required for resolve." };

        var (targetFile, targetRelative, resolveError) = ResolveInsideRepo(repoDir!, path!);
        if (resolveError is not null) return resolveError;
        if (!File.Exists(targetFile)) return new GitConflictsResult { Error = $"File not found in the working tree: {targetRelative}", Path = targetRelative };

        var (text, encoding) = await ReadTextPreservingBomAsync(targetFile);
        var (hunks, _, _) = ConflictModel.Parse(text);
        if (hunks.Count == 0)
            return new GitConflictsResult
            {
                Error = "No conflict markers in this file: it is already resolved. " +
                        "If git still lists it as unmerged, stage it with git_stage.",
                Path = targetRelative,
            };

        var chosen = string.IsNullOrEmpty(content)
            ? (strategy ?? string.Empty).Trim().ToLowerInvariant()
            : ConflictModel.Custom;

        if (chosen.Length == 0)
            return new GitConflictFailureResult
            {
                Error = "A strategy is required: ours, theirs, both (ours then theirs), base (needs merge.conflictStyle=diff3) or custom (with content).",
                Path = targetRelative,
                Hunks = hunks.Count,
            };

        if (!ConflictModel.IsStrategy(chosen))
            return new GitConflictsResult { Error = $"Unknown strategy '{strategy}'. Use ours, theirs, both, base or custom.", Path = targetRelative };

        if (chosen == ConflictModel.Base && hunks.Any(h => !h.HasBase))
            return new GitConflictsResult
            {
                Error = "This file has no ||||||| base section, so 'base' cannot be chosen. " +
                        "Set merge.conflictStyle=diff3 (or zdiff3) and redo the merge to get one.",
                Path = targetRelative,
            };

        if (hunkIndex is { } index && (index < 0 || index >= hunks.Count))
            return new GitConflictFailureResult
            {
                Error = $"There is no hunk {index} in this file: it has {hunks.Count} (0-based).",
                Path = targetRelative,
                Hunks = hunks.Count,
            };

        var (rewritten, resolved, remaining) = ConflictModel.Resolve(text, hunks, chosen, hunkIndex, content);
        await File.WriteAllTextAsync(targetFile, rewritten, encoding);

        var staged = false;
        string? stageError = null;
        if (remaining == 0 && stage)
        {
            var (addExit, _, _, addErr, _) = await GitCli.RunAsync(repoDir!, $"add -- {Q(targetRelative)}", 30);
            staged = addExit == 0;
            if (addExit != 0) stageError = addErr.Trim();
        }

        return new GitConflictResolveResult
        {
            RepoDir = repoDir,
            Path = targetRelative,
            Strategy = chosen,
            ResolvedHunks = resolved,
            RemainingHunks = remaining,
            Staged = staged,
            StageError = stageError,
            Operation = await OperationInProgressAsync(repoDir!),
            Note = remaining == 0 && !stage
                ? "The file has no markers left; stage it with git_stage to mark it resolved."
                : remaining > 0
                    ? "Other hunks remain in this file: call resolve again (optionally with blockIndex) or resolve the rest at once."
                    : null,
        };
    }

    /// <summary>One file's conflict summary, as <c>git_conflicts action=list</c> reports it.</summary>
    private static GitConflictFileInfo Summarize(ParsedConflictFile parsed) => new(
        parsed.Path,
        parsed.Binary,
        parsed.TooLarge,
        parsed.LineCount,
        parsed.Hunks.Count,
        parsed.Hunks.Count > 0
            ? parsed.Hunks.Select(h => new GitConflictHunkPreview(
                h.Index,
                h.StartLine,
                h.EndLine,
                h.OursLabel,
                h.TheirsLabel,
                h.OursLineCount,
                h.TheirsLineCount,
                h.Ours.FirstOrDefault(),
                h.Theirs.FirstOrDefault())).ToList()
            : null);

    private static async Task<ParsedConflictFile> ParseConflictFileAsync(string repoDir, string relative)
    {
        var full = Path.Combine(repoDir, relative.Replace('/', Path.DirectorySeparatorChar));
        var info = new FileInfo(full);
        if (!info.Exists) return new ParsedConflictFile(relative, false, false, 0, []);
        if (info.Length > ConflictModel.MaxParseBytes) return new ParsedConflictFile(relative, false, true, 0, []);

        var bytes = await File.ReadAllBytesAsync(full);
        if (Array.IndexOf(bytes, (byte)0) >= 0) return new ParsedConflictFile(relative, true, false, 0, []);

        var text = DecodeText(bytes, out _);
        var (hunks, lines, _) = ConflictModel.Parse(text);
        return new ParsedConflictFile(relative, false, false, lines.Length, hunks);
    }

    /// <summary>Reads a text file and remembers the encoding its BOM asked for, so a rewrite keeps it.</summary>
    private static async Task<(string Text, Encoding Encoding)> ReadTextPreservingBomAsync(string full)
    {
        var bytes = await File.ReadAllBytesAsync(full);
        var text = DecodeText(bytes, out var encoding);
        return (text, encoding);
    }

    private static string DecodeText(byte[] bytes, out Encoding encoding)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Paths the user gives are always relative to (or inside) the repository being acted on.</summary>
    private static (string Full, string Relative, GitConflictsResult? Error) ResolveInsideRepo(string repoDir, string path)
    {
        var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(repoDir, path));
        var relative = Path.GetRelativePath(repoDir, full);

        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relative))
            return (full, relative, new GitConflictsResult { Error = $"'{path}' is outside the repository ({repoDir}).", Path = path });

        return (full, relative.Replace('\\', '/'), null);
    }

    /// <summary>"merge", "rebase", "cherry-pick", "revert" or null — what the repository is in the middle of.</summary>
    private static async Task<string?> OperationInProgressAsync(string repoDir)
    {
        var (exitCode, _, stdout, _, _) = await GitCli.RunAsync(repoDir, "rev-parse --absolute-git-dir", 20);
        if (exitCode != 0) return null;

        var gitDir = stdout.Trim();
        if (gitDir.Length == 0) return null;

        if (File.Exists(Path.Combine(gitDir, "MERGE_HEAD"))) return "merge";
        if (Directory.Exists(Path.Combine(gitDir, "rebase-merge")) ||
            Directory.Exists(Path.Combine(gitDir, "rebase-apply"))) return "rebase";
        if (File.Exists(Path.Combine(gitDir, "CHERRY_PICK_HEAD"))) return "cherry-pick";
        if (File.Exists(Path.Combine(gitDir, "REVERT_HEAD"))) return "revert";
        return null;
    }

    // ── patches ──────────────────────────────────────────────────────────────
    public async Task<GitPatchResult> PatchAsync(string action, string? name, string? target, string? path,
        bool reverse, bool check, bool confirm, string? directory, string? repoPath)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var (repoDir, error) = await ResolveAsync(repoPath);
        if (error is not null) return GitPatchResult.FromError(error.Message);

        var patches = await PatchDirectoryAsync(repoDir!, directory);
        if (patches.Error is not null) return patches.Error;

        switch (verb)
        {
            case "create":
            {
                var source = (target ?? "working").Trim();
                var args = "diff";
                if (string.Equals(source, "staged", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(source, "cached", StringComparison.OrdinalIgnoreCase))
                    args += " --cached";
                else if (!string.Equals(source, "working", StringComparison.OrdinalIgnoreCase) && source.Length > 0)
                {
                    if (LooksLikeFlag(source))
                        return new GitPatchCreateResult { Error = $"'{source}' is not a revision or range.", Source = source };
                    args += $" {source}";
                }

                if (!string.IsNullOrWhiteSpace(path)) args += $" -- {Q(path!)}";

                var (exitCode, timedOut, stdout, stderr, _) = await GitCli.RunAsync(repoDir!, args, 60);
                if (timedOut) return new GitPatchCreateResult { Error = "git diff timed out." };
                if (exitCode != 0)
                    return new GitPatchCreateResult { Error = $"git diff failed: {stderr.Trim()}", Command = $"git {args}" };
                if (string.IsNullOrWhiteSpace(stdout))
                    return new GitPatchCreateResult
                    {
                        Error = "There is no diff to capture: the tree (or the range) is empty.",
                        Source = source,
                        Command = $"git {args}",
                    };

                var (fileName, nameError) = PatchFileName(name);
                if (nameError is not null) return nameError;

                var full = Path.Combine(patches.Directory!, fileName);
                await File.WriteAllTextAsync(full, stdout, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

                return new GitPatchCreateResult
                {
                    RepoDir = repoDir,
                    Action = "create",
                    Name = fileName,
                    Path = full,
                    Source = source,
                    Bytes = new FileInfo(full).Length,
                    Files = PatchFiles(stdout),
                    Command = $"git {args}",
                    Note = "Apply it later with git_patch action=apply (and reverse=true to undo it).",
                };
            }

            case "list":
            {
                var entries = new DirectoryInfo(patches.Directory!)
                    .EnumerateFiles()
                    .Where(f => f.Extension is ".patch" or ".diff")
                    .OrderByDescending(f => f.LastWriteTimeUtc)
                    .Select(f => new GitPatchEntry(
                        f.Name, f.FullName, f.Length, f.LastWriteTimeUtc.ToString("u"), CountPatchFiles(f.FullName)))
                    .ToList();

                return new GitPatchListResult
                {
                    RepoDir = repoDir, Directory = patches.Directory, Count = entries.Count, Patches = entries,
                };
            }

            case "show":
            {
                var (full, fileError) = ResolvePatch(patches.Directory!, name);
                if (fileError is not null) return fileError;
                if (!File.Exists(full))
                    return new GitPatchResult { Error = $"Patch not found: {name}", Directory = patches.Directory };

                var text = await File.ReadAllTextAsync(full);
                return new GitPatchShowResult
                {
                    Path = full,
                    Name = Path.GetFileName(full),
                    Bytes = new FileInfo(full).Length,
                    Files = PatchFiles(text),
                    Text = ProcessRunner.Truncate(text, 32_000),
                };
            }

            case "apply":
            {
                var (full, fileError) = ResolvePatch(patches.Directory!, name);
                if (fileError is not null) return fileError;
                if (!File.Exists(full))
                    return new GitPatchResult { Error = $"Patch not found: {name}", Directory = patches.Directory };

                var baseArgs = "apply" + (check ? " --check" : "") + (reverse ? " --reverse" : "");
                var first = await GitCli.RunAsync(repoDir!, $"{baseArgs} {Q(full)}", 120);
                if (first.timedOut) return new GitPatchApplyResult { Error = "git apply timed out." };

                var usedThreeWay = false;
                var result = first;

                // A plain apply is all-or-nothing; --3way merges the patch when the context moved.
                if (first.exitCode != 0 && !check)
                {
                    var retry = await GitCli.RunAsync(repoDir!, $"{baseArgs} --3way {Q(full)}", 120);
                    if (retry.timedOut) return new GitPatchApplyResult { Error = "git apply --3way timed out." };
                    if (retry.exitCode == 0) { usedThreeWay = true; result = retry; }
                }

                var output = ProcessRunner.Truncate((result.stdout + result.stderr).Trim(), 4000);
                if (result.exitCode != 0)
                {
                    var conflicts = await UnmergedPathsAsync(repoDir!);
                    return new GitPatchApplyResult
                    {
                        Applied = false,
                        CheckOnly = check,
                        Reversed = reverse,
                        Name = Path.GetFileName(full),
                        Command = $"git {baseArgs} {Q(full)}",
                        Conflicts = conflicts,
                        Error = conflicts.Count > 0
                            ? $"The 3-way apply stopped with {conflicts.Count} conflict(s). Resolve them with git_conflicts."
                            : $"git apply failed: {result.stderr.Trim()}",
                        Hint = reverse ? null : "The tree may already contain this change (try reverse=true) or hold conflicting edits.",
                        Output = output,
                    };
                }

                return new GitPatchApplyResult
                {
                    Applied = !check,
                    CheckOnly = check,
                    Reversed = reverse,
                    ThreeWay = usedThreeWay,
                    Name = Path.GetFileName(full),
                    Files = PatchFiles(await File.ReadAllTextAsync(full)),
                    Command = $"git {baseArgs}{(usedThreeWay ? " --3way" : "")} {Q(full)}",
                    FirstAttempt = usedThreeWay ? ProcessRunner.Truncate((first.stdout + first.stderr).Trim(), 2000) : null,
                    Output = output,
                };
            }

            case "delete":
            {
                var (full, fileError) = ResolvePatch(patches.Directory!, name);
                if (fileError is not null) return fileError;
                if (!File.Exists(full))
                    return new GitPatchResult { Error = $"Patch not found: {name}", Directory = patches.Directory };
                if (!confirm)
                    return new GitPatchResult
                    {
                        Error = "Deleting a patch is irreversible. Pass confirm=true to proceed.",
                        Name = Path.GetFileName(full),
                    };

                File.Delete(full);
                return new GitPatchDeleteResult { Deleted = true, Name = Path.GetFileName(full), Directory = patches.Directory };
            }

            default:
                return new GitPatchResult { Error = $"Unknown action '{action}'. Use create, list, show, apply or delete." };
        }
    }

    /// <summary>The patch folder: <paramref name="directory"/> when given, else <c>&lt;git-dir&gt;/visualmcp-patches</c>.</summary>
    private static async Task<(string? Directory, GitPatchResult? Error)> PatchDirectoryAsync(string repoDir, string? directory)
    {
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var full = Path.GetFullPath(directory!);
            Directory.CreateDirectory(full);
            return (full, null);
        }

        var (exitCode, _, stdout, stderr, _) = await GitCli.RunAsync(repoDir, "rev-parse --absolute-git-dir", 20);
        if (exitCode != 0)
            return (null, new GitPatchResult { Error = $"Could not locate the git directory: {stderr.Trim()}" });

        var dir = Path.Combine(stdout.Trim(), "visualmcp-patches");
        Directory.CreateDirectory(dir);
        return (dir, null);
    }

    private static (string Name, GitPatchResult? Error) PatchFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ($"patch-{DateTime.UtcNow:yyyyMMdd-HHmmss}.patch", null);

        var trimmed = name!.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\') || trimmed.Contains("..") || Path.IsPathRooted(trimmed))
            return (trimmed, new GitPatchResult { Error = "A patch name is a file name, not a path: no separators and no '..'." });

        if (!trimmed.EndsWith(".patch", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.EndsWith(".diff", StringComparison.OrdinalIgnoreCase))
            trimmed += ".patch";

        return (trimmed, null);
    }

    private static (string Full, GitPatchResult? Error) ResolvePatch(string directory, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ("", new GitPatchResult { Error = "A patch name is required (see action=list)." });

        var (fileName, nameError) = PatchFileName(name);
        if (nameError is not null) return ("", nameError);

        return (Path.Combine(directory, fileName), null);
    }

    /// <summary>The files a patch touches, read from its <c>diff --git</c> headers.</summary>
    private static List<string> PatchFiles(string patchText) =>
        patchText.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.StartsWith("diff --git ", StringComparison.Ordinal))
            .Select(line =>
            {
                var parts = line["diff --git ".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return line;
                var first = parts[0];
                return first.StartsWith("a/", StringComparison.Ordinal) ? first[2..] : first;
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static int CountPatchFiles(string full)
    {
        try { return PatchFiles(File.ReadAllText(full)).Count; }
        catch (IOException) { return 0; }
    }

    /// <summary>The files git reports as conflicted right now (empty when the tree is fine).</summary>
    private static async Task<List<GitUnmergedPath>> UnmergedPathsAsync(string repoDir)
    {
        var (exitCode, _, stdout, _, _) = await GitCli.RunAsync(repoDir, "diff --name-only --diff-filter=U", 20);
        if (exitCode != 0) return [];

        return stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => new GitUnmergedPath(line.TrimEnd('\r')))
            .ToList();
    }

    private static async Task<List<string>> UnmergedFileListAsync(string repoDir)
    {
        var (exitCode, _, stdout, _, _) = await GitCli.RunAsync(repoDir, "diff --name-only --diff-filter=U", 20);
        if (exitCode != 0) return [];

        return stdout
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToList();
    }

    private static bool LooksLikeFlag(string value) => value.TrimStart().StartsWith('-');

    private static string Q(string value) => $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}
