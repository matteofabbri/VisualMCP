using System.Text.RegularExpressions;

namespace VisualMCP.Execution;

/// <summary>
/// Reads a run_command script and says when it should have been one run_plan instead: a sleep that
/// polls a job, a job pushed to the background, or several independent heavy commands chained in one
/// script. The note goes back in the run_command answer, so the agent learns it at the moment it
/// takes the long way round. It never changes what runs.
/// </summary>
public static partial class RunCommandAdvisor
{
    [GeneratedRegex(@"\bStart-Sleep\b|(^|[\s;&|(])sleep\s+\d|\btimeout\s+/t\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SleepPattern();

    [GeneratedRegex(@"\bStart-Job\b|\bStart-ThreadJob\b|\bnohup\b|&\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex BackgroundPattern();

    // Start-Process returns at once unless it is told to -Wait: that is a background job too.
    [GeneratedRegex(@"\bStart-Process\b(?![^\r\n;]*\s-Wait\b)", RegexOptions.IgnoreCase)]
    private static partial Regex DetachedProcessPattern();

    [GeneratedRegex(@"\b(dotnet\s+(build|test|run|pack|publish|format|restore)|git\s+(diff|log|status|show|blame|add|commit|push|pull|fetch|reset)|npm\s+(run|test|ci|install)|msbuild)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HeavyCommandPattern();

    static readonly (Regex Pattern, string Tool)[] Equivalents =
    [
        (new Regex(@"\bdotnet\s+build\b|\bmsbuild\b", RegexOptions.IgnoreCase), "build_project"),
        (new Regex(@"\bdotnet\s+test\b", RegexOptions.IgnoreCase), "run_tests"),
    ];

    // Shell git with a dedicated tool: named even when the command is alone, because the tool is the
    // right call on its own, not only inside a run_plan.
    static readonly (Regex Pattern, string Tool)[] GitEquivalents =
    [
        (new Regex(@"\bgit\s+status\b", RegexOptions.IgnoreCase), "git_status"),
        (new Regex(@"\bgit\s+add\b", RegexOptions.IgnoreCase), "git_stage (or git_commit with paths/stageAll)"),
        (new Regex(@"\bgit\s+commit\b(?![^\r\n;]*--amend)", RegexOptions.IgnoreCase), "git_commit"),
        (new Regex(@"\bgit\s+commit\b[^\r\n;]*--amend", RegexOptions.IgnoreCase), "git_amend (message optional; paths/stageTracked/stageAll add changes)"),
        (new Regex(@"\bgit\s+(push|pull|fetch)\b", RegexOptions.IgnoreCase), "git_sync"),
        (new Regex(@"\bgit\s+diff\b", RegexOptions.IgnoreCase), "git_diff"),
        (new Regex(@"\bgit\s+log\b", RegexOptions.IgnoreCase), "git_log"),
        (new Regex(@"\bgit\s+show\b", RegexOptions.IgnoreCase), "git_show"),
        (new Regex(@"\bgit\s+reset\b", RegexOptions.IgnoreCase), "git_reset"),
    ];

    [GeneratedRegex(@"^\s*(?:Start-Sleep\s+(?:-(?:Seconds|s)\s+)?(?<n>\d+)|sleep\s+(?<n>\d+)|timeout\s+/t\s+(?<n>\d+))", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingSleepPattern();

    /// <summary>Seconds a leading sleep longer than this is refused for: it can only be polling.</summary>
    public const int MaxLeadingSleepSeconds = 30;

    /// <summary>
    /// The refusal for a script that OPENS with a long sleep — the polling half of "start a job in the
    /// background, then sleep and read its output files". It is refused before anything runs, so the
    /// wait is never paid; null when the script may run.
    /// </summary>
    public static string? RefuseLeadingSleep(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;
        var m = LeadingSleepPattern().Match(command);
        if (!m.Success || !int.TryParse(m.Groups["n"].Value, out var seconds) || seconds <= MaxLeadingSleepSeconds)
            return null;

        return $"Refused without running: the script opens with a {seconds}s sleep, which can only be polling a " +
               "job started earlier. Nothing was waited for. Read the job's output now without the sleep, and from " +
               "now on run such work as a run_plan step (or run_tests / build_project): they block until the work " +
               "is done, up to 3600s, and return its result — no background job, no sleep, no output files to poll.";
    }

    /// <summary>The advice for this script, or null when a single run_command was the right call.</summary>
    public static string? Advise(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;

        var reasons = new List<string>();
        if (SleepPattern().IsMatch(command))
            reasons.Add("it sleeps to wait for something: run_plan waits for every step itself, so there is nothing to poll");
        if (BackgroundPattern().IsMatch(command) || DetachedProcessPattern().IsMatch(command))
            reasons.Add("it starts a background job: run_plan runs independent steps concurrently and returns when they are done");

        var heavy = HeavyCommandPattern().Matches(command)
            .Select(m => Regex.Replace(m.Value.ToLowerInvariant(), @"\s+", " "))
            .Distinct()
            .ToList();
        if (heavy.Count >= 2)
            reasons.Add($"it chains {heavy.Count} independent commands ({string.Join(", ", heavy)}): make each one a run_plan step, with dependsOn only where one really needs another");

        var git = GitEquivalents.Where(e => e.Pattern.IsMatch(command)).Select(e => e.Tool).Distinct().ToList();
        var gitHint = git.Count == 0
            ? ""
            : $" Shell git has dedicated tools, with structured results: {string.Join(", ", git)}.";

        if (reasons.Count == 0)
            return gitHint.Length == 0 ? null : gitHint.TrimStart();

        var tools = Equivalents.Where(e => e.Pattern.IsMatch(command)).Select(e => e.Tool).Distinct().ToList();
        var toolHint = tools.Count == 0
            ? ""
            : $" Steps with a dedicated tool can be {{ kind: 'tool' }} steps: {string.Join(", ", tools)}.";

        return "This script could have been ONE run_plan call: " + string.Join("; ", reasons) + "." + toolHint + gitHint;
    }
}
