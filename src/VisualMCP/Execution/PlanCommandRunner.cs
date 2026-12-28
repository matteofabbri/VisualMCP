using Snitch.Execution;

namespace VisualMCP.Execution;

/// <summary>
/// Adapts the engine's shell runner to a plan step. A timeout and a cancelled call both end the whole process tree.
/// </summary>
public sealed class PlanCommandRunner(IRunCommandService commands) : IPlanCommandRunner
{
    public Task<RunCommandResult> RunAsync(
        string command, string shell, string? workingDirectory, int timeoutSeconds,
        IReadOnlyDictionary<string, string> environment, CancellationToken ct)
        => commands.RunAsync(command, shell, workingDirectory, timeoutSeconds, environment, ct);
}
