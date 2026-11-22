using System.Text.Json;
using System.Text.Json.Nodes;
using Snitch.Execution;
using Snitch.Workspace;

namespace Snitch.GitHub;

/// <summary>
/// GitHub operations through the authenticated <c>gh</c> CLI: repositories, pull requests, issues,
/// releases, Actions runs and secrets. Reads use <c>--json</c> and come back parsed; the commands
/// that change something visible to others (merge, close, delete, push a secret) require
/// <c>confirm=true</c>. <see cref="RunAsync"/> stays available as a raw escape hatch.
/// </summary>
public interface IGitHubService
{
    Task<GitHubCommandResult> RunAsync(string args, string? workingDirectory, int timeoutSeconds);
    Task<GitHubResult> RepoAsync(string action, string? name, string? description, string? visibility, bool confirm, string? repo, string? directory, bool push);
    Task<GitHubResult> PullRequestAsync(string action, int? number, string? title, string? body, string? baseBranch, string? headBranch, string? mergeMethod, bool deleteBranch, bool confirm, string? repo, string? commentsJson = null, string? reviewEvent = null);
    Task<GitHubResult> IssueAsync(string action, int? number, string? title, string? body, string? labels, bool confirm, string? repo);
    Task<GitHubResult> ReleaseAsync(string action, string? tag, string? title, string? notes, string? asset, bool draft, bool prerelease, bool confirm, string? repo);
    Task<GitHubResult> ActionsAsync(string action, string? runId, string? workflow, string? branch, bool failedOnly, bool confirm, string? repo);
    Task<GitHubResult> SecretsAsync(string action, string? name, string? value, bool confirm, string? repo);

    /// <summary>Branch protection as GitHub reports it: rules, required status checks, rulesets.</summary>
    Task<GitHubBranchProtectionResult> BranchProtectionAsync(string action, string? branch, string? repo);
}

public sealed class GitHubService : IGitHubService
{
    private readonly IRoslynWorkspace _workspace;

    public GitHubService(IRoslynWorkspace workspace) => _workspace = workspace;

    // ── raw escape hatch ─────────────────────────────────────────────────────
    public async Task<GitHubCommandResult> RunAsync(string args, string? workingDirectory, int timeoutSeconds)
    {
        if (string.IsNullOrWhiteSpace(args))
            return new GitHubCommandResult { Error = "Provide gh arguments, e.g. 'repo view' or 'pr list'." };

        return await ExecuteAsync(args, workingDirectory, timeoutSeconds, json: false);
    }

    // ── repositories ─────────────────────────────────────────────────────────
    public async Task<GitHubResult> RepoAsync(string action, string? name, string? description, string? visibility,
        bool confirm, string? repo, string? directory, bool push)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();

        switch (verb)
        {
            case "list":
                return await ExecuteAsync("repo list --json nameWithOwner,description,isPrivate,visibility,updatedAt --limit 50",
                    null, 60, json: true);

            case "view":
                return await ExecuteAsync(
                    $"repo view {Target(repo)} --json name,nameWithOwner,description,isPrivate,visibility,defaultBranchRef,url,stargazerCount,forkCount",
                    null, 60, json: true);

            case "create":
            {
                if (string.IsNullOrWhiteSpace(name)) return new GitHubGateResult { Error = "A repository name is required." };
                var args = $"repo create {name}";
                if (!string.IsNullOrWhiteSpace(description)) args += $" --description {Q(description!)}";
                args += string.Equals(visibility, "public", StringComparison.OrdinalIgnoreCase) ? " --public" : " --private";
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    args += $" --source {Q(directory!)}";
                    if (push) args += " --push";
                }

                return await ExecuteAsync(args, null, 180, json: false);
            }

            case "fork":
                if (string.IsNullOrWhiteSpace(repo)) return new GitHubGateResult { Error = "The repository to fork is required (owner/name)." };
                return await ExecuteAsync($"repo fork {repo} --clone=false", null, 180, json: false);

            case "clone":
                if (string.IsNullOrWhiteSpace(repo)) return new GitHubGateResult { Error = "The repository to clone is required (owner/name)." };
                return await ExecuteAsync($"repo clone {repo}{(string.IsNullOrWhiteSpace(directory) ? "" : $" {Q(directory!)}")}",
                    null, 300, json: false);

            case "edit":
            {
                if (string.IsNullOrWhiteSpace(repo)) return new GitHubGateResult { Error = "The repository is required (owner/name)." };
                var args = $"repo edit {repo}";
                if (!string.IsNullOrWhiteSpace(description)) args += $" --description {Q(description!)}";
                if (!string.IsNullOrWhiteSpace(visibility)) args += $" --visibility {visibility!.ToLowerInvariant()} --accept-visibility-change-consequences";
                if (args == $"repo edit {repo}") return new GitHubGateResult { Error = "Nothing to edit: pass description and/or visibility." };
                return await ExecuteAsync(args, null, 120, json: false);
            }

            case "delete":
                if (string.IsNullOrWhiteSpace(repo)) return new GitHubGateResult { Error = "The repository is required (owner/name)." };
                if (!confirm) return new GitHubGateResult { Error = "Deleting a repository is irreversible. Pass confirm=true to proceed.", Repo = repo };
                return await ExecuteAsync($"repo delete {repo} --yes", null, 120, json: false);

            default:
                return new GitHubGateResult { Error = $"Unknown action '{action}'. Use list, view, create, fork, clone, edit or delete." };
        }
    }

    // ── pull requests ────────────────────────────────────────────────────────
    public async Task<GitHubResult> PullRequestAsync(string action, int? number, string? title, string? body,
        string? baseBranch, string? headBranch, string? mergeMethod, bool deleteBranch, bool confirm, string? repo,
        string? commentsJson = null, string? reviewEvent = null)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var target = Target(repo);

        switch (verb)
        {
            case "list":
                return await ExecuteAsync(
                    $"pr list{target} --json number,title,state,isDraft,author,headRefName,baseRefName,url,updatedAt --limit 40",
                    null, 60, json: true);

            case "view":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                return await ExecuteAsync(
                    $"pr view {number}{target} --json number,title,body,state,isDraft,author,baseRefName,headRefName,mergeable,mergeStateStatus,url,comments,reviews",
                    null, 60, json: true);

            case "create":
            {
                if (string.IsNullOrWhiteSpace(title)) return new GitHubGateResult { Error = "A title is required." };
                var args = $"pr create --title {Q(title!)}";
                args += string.IsNullOrWhiteSpace(body) ? " --body \"\"" : $" --body {Q(body!)}";
                if (!string.IsNullOrWhiteSpace(baseBranch)) args += $" --base {Q(baseBranch!)}";
                if (!string.IsNullOrWhiteSpace(headBranch)) args += $" --head {Q(headBranch!)}";
                return await ExecuteAsync(args + target, null, 120, json: false);
            }

            case "merge":
            {
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                if (!confirm) return new GitHubGateResult { Error = "Merging is visible to others. Pass confirm=true to proceed.", Number = number };
                var method = (mergeMethod ?? "merge").Trim().ToLowerInvariant() switch
                {
                    "merge" => "--merge",
                    "squash" => "--squash",
                    "rebase" => "--rebase",
                    _ => null,
                };
                if (method is null) return new GitHubGateResult { Error = "mergeMethod must be merge, squash or rebase." };
                return await ExecuteAsync($"pr merge {number} {method}{(deleteBranch ? " --delete-branch" : string.Empty)}{target}",
                    null, 180, json: false);
            }

            case "close":
            case "reopen":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                if (!confirm) return new GitHubGateResult { Error = $"Pass confirm=true to {verb} pull request #{number}.", Number = number };
                return await ExecuteAsync($"pr {verb} {number}{target}", null, 120, json: false);

            case "comment":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                if (string.IsNullOrWhiteSpace(body)) return new GitHubGateResult { Error = "A comment body is required." };
                return await ExecuteAsync($"pr comment {number} --body {Q(body!)}{target}", null, 120, json: false);

            case "review":
            {
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                if (!confirm) return new GitHubGateResult { Error = "Posting a review is visible to others. Pass confirm=true to proceed.", Number = number };

                var (payload, payloadError) = BuildReviewPayload(body, reviewEvent, commentsJson);
                if (payloadError is not null) return new GitHubGateResult { Error = payloadError };

                var file = Path.Combine(Path.GetTempPath(), $"vmcp-review-{Guid.NewGuid():N}.json");
                await File.WriteAllTextAsync(file, payload);
                try
                {
                    return await ExecuteAsync(
                        $"api -X POST \"repos/{RepoPath(repo)}/pulls/{number}/reviews\" --input \"{file}\"",
                        null, 120, json: true);
                }
                finally { try { File.Delete(file); } catch { /* best effort */ } }
            }

            case "review-comments":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                return await ExecuteAsync(
                    $"api \"repos/{RepoPath(repo)}/pulls/{number}/comments?per_page=100\"", null, 90, json: true);

            case "checks":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                // gh exits non-zero when a check failed; the JSON is still the answer.
                return await ExecuteAsync($"pr checks {number}{target} --json name,state,bucket,link,description,event",
                    null, 120, json: true);

            case "diff":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                return await ExecuteAsync($"pr diff {number}{target}", null, 120, json: false);

            case "checkout":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                return await ExecuteAsync($"pr checkout {number}{target}", null, 180, json: false);

            case "ready":
                if (number is null) return new GitHubGateResult { Error = "A pull request number is required." };
                return await ExecuteAsync($"pr ready {number}{target}", null, 120, json: false);

            default:
                return new GitHubGateResult { Error = $"Unknown action '{action}'. Use list, view, create, merge, close, reopen, comment, review, review-comments, checks, diff, checkout or ready." };
        }
    }

    /// <summary>
    /// The review payload GitHub's create-review endpoint takes: an event, an optional body and
    /// zero or more comments, each anchored to a line (or an offset) of the diff. Validated here so a
    /// malformed comment is a message, not a 422 from the API.
    /// </summary>
    public static (string Payload, string? Error) BuildReviewPayload(string? body, string? reviewEvent, string? commentsJson)
    {
        var reviewEventName = (reviewEvent ?? "comment").Trim().ToLowerInvariant() switch
        {
            "" or "comment" => "COMMENT",
            "approve" => "APPROVE",
            "request-changes" or "request_changes" or "requestchanges" => "REQUEST_CHANGES",
            _ => null,
        };

        if (reviewEventName is null)
            return ("", "reviewEvent must be comment, approve or request-changes.");

        var comments = new JsonArray();
        if (!string.IsNullOrWhiteSpace(commentsJson))
        {
            JsonDocument document;
            try { document = JsonDocument.Parse(commentsJson!); }
            catch (JsonException ex) { return ("", $"comments is not valid JSON: {ex.Message}"); }

            using (document)
            {
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                    return ("", "comments must be a JSON array: [{ \"path\": \"src/A.cs\", \"line\": 42, \"side\": \"RIGHT\", \"body\": \"…\" }].");

                var index = 0;
                foreach (var item in document.RootElement.EnumerateArray())
                {
                    index++;
                    if (item.ValueKind != JsonValueKind.Object)
                        return ("", $"comment {index} is not an object.");

                    var path = StringProperty(item, "path");
                    var text = StringProperty(item, "body");
                    var line = IntProperty(item, "line");
                    var position = IntProperty(item, "position");
                    var side = (StringProperty(item, "side") ?? "RIGHT").ToUpperInvariant();

                    if (string.IsNullOrWhiteSpace(path)) return ("", $"comment {index} needs 'path'.");
                    if (string.IsNullOrWhiteSpace(text)) return ("", $"comment {index} needs 'body'.");
                    if (line is null && position is null)
                        return ("", $"comment {index} needs 'line' (a line number in the diff) or 'position' (an offset into the diff).");
                    if (side is not ("RIGHT" or "LEFT"))
                        return ("", $"comment {index}: 'side' must be RIGHT (the new file) or LEFT (the old one).");

                    var comment = new JsonObject
                    {
                        ["path"] = path,
                        ["body"] = text,
                        ["side"] = side,
                    };
                    if (line is { } l) comment["line"] = l;
                    if (position is { } p) comment["position"] = p;
                    comments.Add(comment);
                }
            }
        }

        if (comments.Count == 0 && string.IsNullOrWhiteSpace(body))
            return ("", "A review needs a body or at least one line comment.");

        var root = new JsonObject
        {
            ["body"] = body ?? string.Empty,
            ["event"] = reviewEventName,
            ["comments"] = comments,
        };

        return (root.ToJsonString(), null);
    }

    // ── branch protection ────────────────────────────────────────────────────
    public async Task<GitHubBranchProtectionResult> BranchProtectionAsync(string action, string? branch, string? repo)
    {
        var verb = (action ?? "get").Trim().ToLowerInvariant();
        if (verb is not ("get" or "checks" or "rules"))
            return new GitHubBranchProtectionResult { Error = $"Unknown action '{action}'. Use get, checks or rules." };

        var target = RepoPath(repo);
        var resolved = branch;

        if (string.IsNullOrWhiteSpace(resolved))
        {
            var info = await ApiAsync($"repos/{target}", 60);
            if (info.ExitCode != 0) return ApiFailure(info, "the repository");
            resolved = info.Data is { } data && data.TryGetProperty("default_branch", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(resolved))
                return new GitHubBranchProtectionResult { Error = "Could not read the default branch of the repository: pass branch." };
        }

        var encoded = Uri.EscapeDataString(resolved!);

        if (verb == "rules")
        {
            var rules = await ApiAsync($"repos/{target}/rules/branches/{encoded}", 60);
            if (rules.ExitCode != 0) return ApiFailure(rules, $"the rules for branch '{resolved}'");

            var count = rules.Data is { ValueKind: JsonValueKind.Array } array ? array.GetArrayLength() : 0;
            return new GitHubBranchProtectionResult
            {
                Branch = resolved,
                RulesetCount = count,
                Rules = rules.Data,
                Note = count == 0 ? "No repository ruleset applies to this branch." : null,
            };
        }

        var branchInfo = await ApiAsync($"repos/{target}/branches/{encoded}", 60);
        if (branchInfo.ExitCode != 0) return ApiFailure(branchInfo, $"branch '{resolved}'");

        var isProtected = branchInfo.Data is { } infoData &&
                          infoData.TryGetProperty("protected", out var flag) &&
                          flag.ValueKind == JsonValueKind.True;

        if (verb == "checks")
        {
            var checks = await ApiAsync($"repos/{target}/branches/{encoded}/protection/required_status_checks", 60);
            if (checks.ExitCode != 0)
                return new GitHubBranchProtectionResult
                {
                    Branch = resolved,
                    ProtectedBranch = isProtected,
                    Configured = false,
                    Error = ApiFailureMessage(checks, "the required status checks"),
                    Hint = isProtected ? "Reading the protection rules needs a token with admin access to the repository." : "The branch is not protected.",
                };

            return new GitHubBranchProtectionResult
            {
                Branch = resolved,
                ProtectedBranch = isProtected,
                Configured = true,
                Strict = checks.Data is { } d && d.TryGetProperty("strict", out var strict) && strict.ValueKind == JsonValueKind.True,
                Contexts = ArrayOfStrings(checks.Data, "contexts"),
                Checks = checks.Data is { } detail && detail.TryGetProperty("checks", out var checkArray) ? checkArray : null,
                Data = checks.Data,
            };
        }

        if (!isProtected)
            return new GitHubBranchProtectionResult
            {
                Branch = resolved,
                Protected = false,
                Note = "This branch has no branch protection rules; action=rules shows repository rulesets that may still apply.",
            };

        var protection = await ApiAsync($"repos/{target}/branches/{encoded}/protection", 60);
        return protection.ExitCode == 0
            ? new GitHubBranchProtectionResult
            {
                Branch = resolved,
                Protected = true,
                RequiredStatusChecks = protection.Data is { } p && p.TryGetProperty("required_status_checks", out var rsc) ? rsc : null,
                PullRequestReviews = protection.Data is { } p2 && p2.TryGetProperty("required_pull_request_reviews", out var rpr) ? rpr : null,
                EnforceAdmins = protection.Data is { } p3 && p3.TryGetProperty("enforce_admins", out var ea) ? ea : null,
                Restrictions = protection.Data is { } p4 && p4.TryGetProperty("restrictions", out var re) ? re : null,
                Data = protection.Data,
            }
            : new GitHubBranchProtectionResult
            {
                Branch = resolved,
                Protected = true,
                Error = ApiFailureMessage(protection, "the protection rules"),
                Hint = "GitHub returns the protection detail only to a token with admin access to the repository.",
            };
    }

    // ── issues ───────────────────────────────────────────────────────────────
    public async Task<GitHubResult> IssueAsync(string action, int? number, string? title, string? body,
        string? labels, bool confirm, string? repo)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var target = Target(repo);

        switch (verb)
        {
            case "list":
                return await ExecuteAsync(
                    $"issue list{target} --json number,title,state,author,labels,url,updatedAt --limit 40",
                    null, 60, json: true);

            case "view":
                if (number is null) return new GitHubGateResult { Error = "An issue number is required." };
                return await ExecuteAsync($"issue view {number}{target} --json number,title,body,state,author,labels,comments,url",
                    null, 60, json: true);

            case "create":
            {
                if (string.IsNullOrWhiteSpace(title)) return new GitHubGateResult { Error = "A title is required." };
                var args = $"issue create --title {Q(title!)}";
                args += string.IsNullOrWhiteSpace(body) ? " --body \"\"" : $" --body {Q(body!)}";
                if (!string.IsNullOrWhiteSpace(labels)) args += $" --label {Q(labels!)}";
                return await ExecuteAsync(args + target, null, 120, json: false);
            }

            case "close":
            case "reopen":
                if (number is null) return new GitHubGateResult { Error = "An issue number is required." };
                if (!confirm) return new GitHubGateResult { Error = $"Pass confirm=true to {verb} issue #{number}.", Number = number };
                return await ExecuteAsync($"issue {verb} {number}{target}", null, 120, json: false);

            case "comment":
                if (number is null) return new GitHubGateResult { Error = "An issue number is required." };
                if (string.IsNullOrWhiteSpace(body)) return new GitHubGateResult { Error = "A comment body is required." };
                return await ExecuteAsync($"issue comment {number} --body {Q(body!)}{target}", null, 120, json: false);

            default:
                return new GitHubGateResult { Error = $"Unknown action '{action}'. Use list, view, create, close, reopen or comment." };
        }
    }

    // ── releases ─────────────────────────────────────────────────────────────
    public async Task<GitHubResult> ReleaseAsync(string action, string? tag, string? title, string? notes,
        string? asset, bool draft, bool prerelease, bool confirm, string? repo)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var target = Target(repo);

        switch (verb)
        {
            case "list":
                return await ExecuteAsync($"release list{target} --json tagName,name,isDraft,isPrerelease,publishedAt --limit 30",
                    null, 60, json: true);

            case "view":
                if (string.IsNullOrWhiteSpace(tag)) return new GitHubGateResult { Error = "A tag is required." };
                return await ExecuteAsync($"release view {tag}{target} --json tagName,name,body,isDraft,isPrerelease,publishedAt,assets,url",
                    null, 60, json: true);

            case "create":
            {
                if (string.IsNullOrWhiteSpace(tag)) return new GitHubGateResult { Error = "A tag is required (e.g. v1.2.0)." };
                var args = $"release create {tag}";
                if (!string.IsNullOrWhiteSpace(title)) args += $" --title {Q(title!)}";
                args += string.IsNullOrWhiteSpace(notes) ? " --generate-notes" : $" --notes {Q(notes!)}";
                if (draft) args += " --draft";
                if (prerelease) args += " --prerelease";
                if (!string.IsNullOrWhiteSpace(asset)) args += $" {Q(asset!)}";
                return await ExecuteAsync(args + target, null, 300, json: false);
            }

            case "upload":
                if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(asset))
                    return new GitHubGateResult { Error = "Both a tag and one or more asset paths are required." };
                return await ExecuteAsync($"release upload {tag} {asset}{target}", null, 600, json: false);

            case "delete":
                if (string.IsNullOrWhiteSpace(tag)) return new GitHubGateResult { Error = "A tag is required." };
                if (!confirm) return new GitHubGateResult { Error = "Deleting a release is irreversible. Pass confirm=true to proceed.", Tag = tag };
                return await ExecuteAsync($"release delete {tag} --yes{target}", null, 120, json: false);

            default:
                return new GitHubGateResult { Error = $"Unknown action '{action}'. Use list, view, create, upload or delete." };
        }
    }

    // ── actions ──────────────────────────────────────────────────────────────
    public async Task<GitHubResult> ActionsAsync(string action, string? runId, string? workflow, string? branch,
        bool failedOnly, bool confirm, string? repo)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var target = Target(repo);

        switch (verb)
        {
            case "list":
            {
                var args = $"run list{target} --json databaseId,name,displayTitle,status,conclusion,headBranch,event,createdAt --limit 20";
                if (!string.IsNullOrWhiteSpace(workflow)) args += $" --workflow {Q(workflow!)}";
                if (!string.IsNullOrWhiteSpace(branch)) args += $" --branch {Q(branch!)}";
                return await ExecuteAsync(args, null, 90, json: true);
            }

            case "view":
                if (string.IsNullOrWhiteSpace(runId)) return new GitHubGateResult { Error = "A run id is required (see action=list)." };
                return await ExecuteAsync($"run view {runId}{target} --json databaseId,name,status,conclusion,headBranch,event,jobs,url",
                    null, 90, json: true);

            case "logs":
                if (string.IsNullOrWhiteSpace(runId)) return new GitHubGateResult { Error = "A run id is required (see action=list)." };
                return await ExecuteAsync($"run view {runId}{target} --log", null, 180, json: false);

            case "rerun":
                if (string.IsNullOrWhiteSpace(runId)) return new GitHubGateResult { Error = "A run id is required (see action=list)." };
                if (!confirm) return new GitHubGateResult { Error = "Rerunning a workflow is visible to others. Pass confirm=true to proceed.", RunId = runId };
                return await ExecuteAsync($"run rerun {runId}{(failedOnly ? " --failed" : string.Empty)}{target}", null, 120, json: false);

            case "cancel":
                if (string.IsNullOrWhiteSpace(runId)) return new GitHubGateResult { Error = "A run id is required (see action=list)." };
                if (!confirm) return new GitHubGateResult { Error = "Cancelling a run is visible to others. Pass confirm=true to proceed.", RunId = runId };
                return await ExecuteAsync($"run cancel {runId}{target}", null, 120, json: false);

            case "workflows":
                return await ExecuteAsync($"workflow list{target} --json id,name,path,state --limit 60", null, 90, json: true);

            case "dispatch":
            {
                if (string.IsNullOrWhiteSpace(workflow)) return new GitHubGateResult { Error = "A workflow (name or file) is required." };
                if (!confirm) return new GitHubGateResult { Error = "Dispatching a workflow is visible to others. Pass confirm=true to proceed.", Workflow = workflow };
                var args = $"workflow run {Q(workflow!)}";
                if (!string.IsNullOrWhiteSpace(branch)) args += $" --ref {Q(branch!)}";
                return await ExecuteAsync(args + target, null, 120, json: false);
            }

            default:
                return new GitHubGateResult { Error = $"Unknown action '{action}'. Use list, view, logs, rerun, cancel, workflows or dispatch." };
        }
    }

    // ── secrets ──────────────────────────────────────────────────────────────
    public async Task<GitHubResult> SecretsAsync(string action, string? name, string? value, bool confirm, string? repo)
    {
        var verb = (action ?? "list").Trim().ToLowerInvariant();
        var target = Target(repo);

        switch (verb)
        {
            case "list":
                return await ExecuteAsync($"secret list{target} --json name,updatedAt", null, 60, json: true);

            case "set":
                if (string.IsNullOrWhiteSpace(name)) return new GitHubGateResult { Error = "A secret name is required." };
                if (string.IsNullOrWhiteSpace(value)) return new GitHubGateResult { Error = "A secret value is required." };
                if (!confirm) return new GitHubGateResult { Error = "Writing a repository secret changes remote configuration. Pass confirm=true to proceed.", Name = name };
                // The value travels on the command line and is never echoed in the result.
                return await ExecuteAsync($"secret set {name} --body {Q(value!)}{target}", null, 120, json: false);

            case "delete":
                if (string.IsNullOrWhiteSpace(name)) return new GitHubGateResult { Error = "A secret name is required." };
                if (!confirm) return new GitHubGateResult { Error = "Deleting a secret is irreversible. Pass confirm=true to proceed.", Name = name };
                return await ExecuteAsync($"secret delete {name}{target}", null, 120, json: false);

            default:
                return new GitHubGateResult { Error = $"Unknown action '{action}'. Use list, set or delete." };
        }
    }

    // ── plumbing ─────────────────────────────────────────────────────────────
    private async Task<GitHubCommandResult> ExecuteAsync(string args, string? workingDirectory, int timeoutSeconds, bool json)
    {
        if (timeoutSeconds < 1) timeoutSeconds = 1;
        if (timeoutSeconds > 900) timeoutSeconds = 900;

        string dir;
        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            if (!Directory.Exists(workingDirectory)) return new GitHubCommandResult { Error = $"Working directory not found: {workingDirectory}" };
            dir = Path.GetFullPath(workingDirectory);
        }
        else dir = WorkingDirectory();

        var (exitCode, timedOut, stdout, stderr, elapsed) = await ProcessRunner.RunAsync("gh", args, dir, timeoutSeconds);

        if (timedOut) return new GitHubCommandResult { Error = $"gh timed out after {timeoutSeconds}s.", Command = $"gh {args}" };

        JsonElement? data = null;
        if (json && exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            try
            {
                using var document = JsonDocument.Parse(stdout);
                data = document.RootElement.Clone();
            }
            catch (JsonException) { /* fall back to the raw text */ }
        }

        return new GitHubCommandResult
        {
            Command = $"gh {args}",
            WorkingDirectory = dir,
            ExitCode = exitCode,
            Succeeded = exitCode == 0,
            ElapsedMs = (int)elapsed.TotalMilliseconds,
            Data = data,
            Stdout = ProcessRunner.Truncate(stdout, 24_000),
            Stderr = ProcessRunner.Truncate(stderr, 8_000),
            Note = exitCode != 0 && (stderr + stdout).Contains("not found", StringComparison.OrdinalIgnoreCase)
                ? "If gh is not installed or not authenticated, run 'gh auth login' once in a terminal."
                : null,
        };
    }

    private string WorkingDirectory()
    {
        var solutionPath = _workspace.LoadedSolutionPath;
        return solutionPath is not null ? Path.GetDirectoryName(solutionPath)! : Directory.GetCurrentDirectory();
    }

    /// <summary>`gh api` against one endpoint, parsed; the exit code and stderr stay available so a 403/404 can be told apart.</summary>
    private async Task<(int ExitCode, JsonElement? Data, string Stdout, string Stderr)> ApiAsync(string endpoint, int timeoutSeconds)
    {
        var (exitCode, timedOut, stdout, stderr, _) =
            await ProcessRunner.RunAsync("gh", $"api \"{endpoint}\"", WorkingDirectory(), timeoutSeconds);

        if (timedOut) return (-1, null, stdout, $"gh api timed out after {timeoutSeconds}s.");

        JsonElement? data = null;
        if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
        {
            try
            {
                using var document = JsonDocument.Parse(stdout);
                data = document.RootElement.Clone();
            }
            catch (JsonException) { /* not JSON */ }
        }

        return (exitCode, data, stdout, stderr);
    }

    private static string ApiFailureMessage((int ExitCode, JsonElement? Data, string Stdout, string Stderr) response, string what)
    {
        var detail = string.IsNullOrWhiteSpace(response.Stderr) ? response.Stdout.Trim() : response.Stderr.Trim();
        return $"gh api could not read {what}: {ProcessRunner.Truncate(detail, 2000)}";
    }

    private static GitHubBranchProtectionResult ApiFailure(
        (int ExitCode, JsonElement? Data, string Stdout, string Stderr) response, string what) =>
        new()
        {
            Error = ApiFailureMessage(response, what),
            Hint = response.Stderr.Contains("403", StringComparison.Ordinal)
                ? "The branch protection detail needs a token with admin access to the repository."
                : response.Stderr.Contains("404", StringComparison.Ordinal) ? "Check the branch name and the repository." : null,
        };

    private static string? StringProperty(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? IntProperty(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed) ? parsed : null;

    private static List<string> ArrayOfStrings(JsonElement? element, string name)
    {
        if (element is not { ValueKind: JsonValueKind.Object } data) return [];
        if (!data.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array) return [];
        return array.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).ToList();
    }

    /// <summary>`owner/name` when the caller named a repository; gh's own `{owner}/{repo}` placeholders otherwise.</summary>
    private static string RepoPath(string? repo) => string.IsNullOrWhiteSpace(repo) ? "{owner}/{repo}" : repo!;

    /// <summary>`--repo owner/name` when the caller named a repository; empty otherwise.</summary>
    private static string Target(string? repo) =>
        string.IsNullOrWhiteSpace(repo) ? string.Empty : $" --repo {repo}";

    private static string Q(string value) => $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
}
