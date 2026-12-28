using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace VisualMCP.Execution;

/// <summary>
/// What a plan started and must not leave behind: programs, containers and the scratch folder. Everything is
/// registered before it is waited for, so a start that fails halfway is cleaned up as well.
/// </summary>
internal sealed class PlanScope(IPlanToolInvoker tools, string defaultDirectory, string? scratch)
{
    private readonly ConcurrentStack<Running> _running = new();

    public async Task<object> StartServiceAsync(PlanStep step, CancellationToken ct)
    {
        if (await step.Ready.AlreadyTakenAsync(ct).ConfigureAwait(false) is { } taken)
            throw new PlanStepException(taken);

        var timer = Stopwatch.StartNew();
        var process = await PlanServiceProcess.StartAsync(step, defaultDirectory).ConfigureAwait(false);
        _running.Push(new Running(step.Id, "service", () => Task.FromResult(process.Output), () => process.HasExited, async () =>
        {
            await process.StopAsync().ConfigureAwait(false);
            return null;
        }));

        var problem = await step.Ready.WaitAsync(
            () => Task.FromResult(process.Output),
            () => process.HasExited ? $"it exited with code {process.ExitCode} before it was ready" : null,
            TimeSpan.FromSeconds(step.TimeoutSeconds), ct).ConfigureAwait(false);
        if (problem is not null)
            throw new PlanStepException(problem);

        return new { pid = process.Pid, readyAfterMs = timer.ElapsedMilliseconds };
    }

    public async Task<object> StartContainerAsync(PlanStep step, CancellationToken ct)
    {
        // Always removed with its stop, and by default named by the plan: a name of ours can be removed safely
        // even when docker failed halfway, a name chosen by the caller could be a container that was already there.
        var arguments = step.Arguments!.Value.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var ours = !arguments.ContainsKey("name");
        if (ours)
            arguments["name"] = JsonSerializer.SerializeToElement($"visualmcp-{Guid.NewGuid():N}"[..22]);
        arguments["detach"] = arguments["removeWhenStopped"] = JsonSerializer.SerializeToElement(true);

        var timer = Stopwatch.StartNew();
        var started = await CallAsync("docker_run", arguments, ct).ConfigureAwait(false);
        var id = Text(started, "containerId");
        if (id is null)
        {
            if (ours)
                await RemoveAsync(arguments["name"].GetString()!).ConfigureAwait(false);
            throw new PlanStepException(Text(started, "error") ?? "docker did not return a container id.");
        }

        async Task<string> Logs() =>
            Text(await CallAsync("docker_logs", new() { ["container"] = JsonSerializer.SerializeToElement(id) }, CancellationToken.None)
                .ConfigureAwait(false), "logs") ?? "";
        _running.Push(new Running(step.Id, "container", Logs, () => false, () => RemoveAsync(id)));

        var problem = await step.Ready
            .WaitAsync(Logs, () => null, TimeSpan.FromSeconds(step.TimeoutSeconds), ct).ConfigureAwait(false);
        if (problem is not null)
            throw new PlanStepException(problem);

        return new { containerId = id[..Math.Min(12, id.Length)], name = Text(started, "container"), readyAfterMs = timer.ElapsedMilliseconds };
    }

    /// <summary>Stops everything, last started first. The output is reported only when it helps: on request.</summary>
    public async Task<IReadOnlyList<object>> StopAsync(bool withOutput, int outputChars)
    {
        var report = new List<object>();
        while (_running.TryPop(out var item))
        {
            var exitedEarly = item.HasExited();
            string? output = null;
            if (withOutput || exitedEarly)
            {
                try { output = await item.Output().ConfigureAwait(false); }
                catch (Exception ex) { output = $"(output not available: {ex.Message})"; }
            }

            string? error;
            try { error = await item.Stop().ConfigureAwait(false); }
            catch (Exception ex) { error = ex.Message; }

            report.Add(new
            {
                id = item.Id,
                kind = item.Kind,
                stopped = error is null,
                exitedEarly,
                error,
                output = output is null || output.Length <= outputChars ? output : "…" + output[^outputChars..],
            });
        }

        return report;
    }

    /// <summary>Deletes the scratch folder; a program that has just stopped may hold a file a moment longer.</summary>
    public async Task<object?> DeleteScratchAsync()
    {
        if (scratch is null)
            return null;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Directory.Exists(scratch))
                    Directory.Delete(scratch, recursive: true);
                return new { path = scratch, deleted = true, error = (string?)null };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10)
                    return new { path = scratch, deleted = false, error = (string?)ex.Message };
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }

    private async Task<string?> RemoveAsync(string container)
    {
        var removed = await CallAsync("docker_rm", new()
        {
            ["container"] = JsonSerializer.SerializeToElement(container),
            ["force"] = JsonSerializer.SerializeToElement(true),
            ["volumes"] = JsonSerializer.SerializeToElement(true), // the anonymous ones only
        }, CancellationToken.None).ConfigureAwait(false);
        return Text(removed, "error");
    }

    private async Task<JsonElement> CallAsync(string tool, Dictionary<string, JsonElement> arguments, CancellationToken ct) =>
        PlanJson.ToElement(await tools.InvokeAsync(tool, JsonSerializer.SerializeToElement(arguments), ct).ConfigureAwait(false));

    private static string? Text(JsonElement json, string name) =>
        json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <param name="Stop">Returns what went wrong, or null.</param>
    private sealed record Running(string Id, string Kind, Func<Task<string>> Output, Func<bool> HasExited, Func<Task<string?>> Stop);
}
