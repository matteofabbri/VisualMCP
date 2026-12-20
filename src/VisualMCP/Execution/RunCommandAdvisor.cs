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

    [GeneratedRegex(@"\b(dotnet\s+(build|test|run|pack|publish|format|restore)|git\s+(diff|log|status|show|blame)|npm\s+(run|test|ci|install)|msbuild)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HeavyCommandPattern();

    static readonly (Regex Pattern, string Tool)[] Equivalents =
    [
        (new Regex(@"\bdotnet\s+build\b|\bmsbuild\b", RegexOptions.IgnoreCase), "build_project"),
        (new Regex(@"\bdotnet\s+test\b", RegexOptions.IgnoreCase), "run_tests"),
        (new Regex(@"\bgit\s+diff\b", RegexOptions.IgnoreCase), "git_diff"),
        (new Regex(@"\bgit\s+log\b", RegexOptions.IgnoreCase), "git_log"),
        (new Regex(@"\bgit\s+status\b", RegexOptions.IgnoreCase), "git_status"),
    ];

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

        if (reasons.Count == 0)
            return null;

        var tools = Equivalents.Where(e => e.Pattern.IsMatch(command)).Select(e => e.Tool).Distinct().ToList();
        var toolHint = tools.Count == 0
            ? ""
            : $" Steps with a dedicated tool can be {{ kind: 'tool' }} steps: {string.Join(", ", tools)}.";

        return "This script could have been ONE run_plan call: " + string.Join("; ", reasons) + "." + toolHint;
    }
}
