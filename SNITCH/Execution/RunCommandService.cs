using Snitch.Workspace;

namespace Snitch.Execution;

public interface IRunCommandService
{
    Task<RunCommandResult> RunAsync(
        string command, string shell, string? workingDirectory, int timeoutSeconds,
        IReadOnlyDictionary<string, string>? environment = null, CancellationToken cancellationToken = default);
}

public sealed class RunCommandService : IRunCommandService
{
    private readonly IRoslynWorkspace _workspace;
    private readonly SnitchOptions _options;

    public RunCommandService(IRoslynWorkspace workspace, SnitchOptions options)
    {
        _workspace = workspace;
        _options = options;
    }

    public async Task<RunCommandResult> RunAsync(
        string command, string shell, string? workingDirectory, int timeoutSeconds,
        IReadOnlyDictionary<string, string>? environment = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(command))
            return new RunCommandResult { Error = "No command provided." };

        if (timeoutSeconds < 1) timeoutSeconds = 1;
        if (timeoutSeconds > 3600) timeoutSeconds = 3600;

        string workDir;
        if (workingDirectory is not null)
        {
            if (!Directory.Exists(workingDirectory))
                return new RunCommandResult { Error = $"Working directory not found: {workingDirectory}" };
            workDir = Path.GetFullPath(workingDirectory);
        }
        else
        {
            var slnPath = _workspace.LoadedSolutionPath;
            workDir = slnPath is not null ? Path.GetDirectoryName(slnPath)! : Directory.GetCurrentDirectory();
        }

        var (script, error) = await ShellScript.CreateAsync(command, shell, _options.TempFilePrefix);
        if (script is null)
            return new RunCommandResult { Error = error };

        try
        {
            var (exitCode, timedOut, stdout, stderr, elapsed) =
                await ProcessRunner.RunAsync(
                    script.Executable, script.Arguments, workDir, timeoutSeconds, environment, cancellationToken);

            return new RunCommandResult
            {
                Shell = script.Kind,
                WorkingDirectory = workDir,
                TimedOut = timedOut,
                ExitCode = timedOut ? null : exitCode,
                DurationMs = (long)elapsed.TotalMilliseconds,
                Note = timedOut
                    ? $"Command was still running after {timeoutSeconds}s and was stopped. Output below is what it produced so far."
                    : (exitCode == 0 ? "Command completed successfully." : $"Command exited with code {exitCode}."),
                Stdout = ProcessRunner.Truncate(stdout),
                Stderr = ProcessRunner.Truncate(stderr),
            };
        }
        finally
        {
            script.Delete();
        }
    }
}
