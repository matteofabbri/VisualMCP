using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Execution;
using Snitch.Platform;
using VisualMCP.Execution;

namespace VisualMCP.Tools.Execution;

[McpServerToolType]
public static class RunCommandTool
{
    [McpServerTool(Name = "run_command"), Description(
        "Run ONE shell command or script and return its stdout, stderr, exit code and duration. " +
        "Use this for a single build/export/packaging script — including PowerShell that spawns nested " +
        "PowerShell, bash with grep/sed pipelines, '&' call operators, redirection, or very long commands — " +
        "that a sandboxed shell refuses to validate or rejects as too long. " +
        "For SEVERAL independent things (a build and then tests, a check, a diff), for anything you would " +
        "otherwise start in the background and poll with a sleep, or for the same command over a list, use " +
        "run_plan instead: one call, steps run concurrently where they can, and it waits for all of them. " +
        "The command text is written to a temporary script file and executed by the chosen shell (PowerShell " +
        "by default on Windows, bash elsewhere), so multi-line input, quotes, escapes and nested processes work " +
        "as-is, with no length limit. Runs locally with the server's privileges; it enforces a timeout and then " +
        "kills the whole process tree, returning whatever output was produced. When the script looks like it " +
        "should have been a run_plan, the answer's note says so; a script that opens with a sleep longer than 30s " +
        "is refused before it runs, because it can only be polling a background job.")]
    public static async Task<RunCommandResult> RunCommand(
        IRunCommandService cmd,
        [Description("The command or script text to execute. May span multiple lines; no length limit.")] string command,
        [Description("Shell to run it in: 'powershell' (Windows PowerShell), 'pwsh' (PowerShell 7+), 'cmd' (Windows only), or 'bash'. Default: 'powershell' on Windows, 'bash' elsewhere.")] string? shell = null,
        [Description("Working directory. Defaults to the loaded solution's directory, or the server's current directory.")] string? workingDirectory = null,
        [Description("Timeout in seconds before the process tree is killed (default: 120, max: 3600).")] int timeoutSeconds = 120,
        CancellationToken cancellationToken = default)
    {
        if (RunCommandAdvisor.RefuseLeadingSleep(command) is { } refusal)
            return new RunCommandResult { Error = refusal, Note = refusal };

        var started = DateTimeOffset.UtcNow;
        var result = await cmd.RunAsync(command, shell ?? HostSystem.DefaultShell, workingDirectory, timeoutSeconds,
            cancellationToken: cancellationToken);
        var notes = new[]
            {
                result.Note,
                RunCommandAdvisor.Advise(command),
                RunCommandHistory.Shared.Record(command, started, DateTimeOffset.UtcNow),
            }
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToList();
        return notes.Count == 0 ? result : result with { Note = string.Join(" ", notes) };
    }
}