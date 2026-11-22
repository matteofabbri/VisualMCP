using System.Text.Json;
using Snitch.Execution;

namespace Snitch.Docker;

/// <summary>
/// Docker operations over the local engine: containers (list, inspect, logs, lifecycle, remove,
/// run), images, networks, volumes, one-shot stats and docker compose. Every call degrades to a
/// structured <c>{ error }</c> when the engine is not reachable, so callers never see an exception.
/// </summary>
public interface IDockerService
{
    /// <summary>Engine availability plus the running (or all) containers.</summary>
    Task<DockerEngineResult> RunAsync(bool includeStopped);

    Task<DockerPsResult> PsAsync(bool all, string? filter);
    Task<DockerInspectResult> InspectAsync(string container);
    Task<DockerLogsResult> LogsAsync(string container, int tail, bool timestamps, string? since);
    Task<DockerControlResult> ControlAsync(string action, string container);
    Task<DockerRemoveResult> RemoveAsync(string container, bool force, bool volumes);
    Task<DockerRunResult> RunContainerAsync(
        string image, string? name, string[]? ports, string[]? env, string[]? volumes,
        string? command, string? network, bool detach, bool removeWhenStopped);
    Task<DockerImagesResult> ImagesAsync(string? reference);
    Task<DockerPullResult> PullAsync(string image);
    Task<DockerRemoveImageResult> RemoveImageAsync(string image, bool force);
    Task<DockerNetworksResult> NetworksAsync();
    Task<DockerVolumesResult> VolumesAsync();
    Task<DockerStatsResult> StatsAsync();
    Task<DockerComposeResult> ComposeAsync(string action, string? file, string? projectName, string? service);
    Task<DockerPruneResult> PruneAsync(string target, bool confirm);
}

public sealed class DockerService : IDockerService
{
    private static readonly string[] LifecycleActions = ["start", "stop", "restart", "pause", "unpause", "kill"];
    private static readonly string[] ComposeActions = ["up", "down", "ps", "logs", "restart", "stop", "start", "pull", "build"];

    // ── status ───────────────────────────────────────────────────────────────
    public async Task<DockerEngineResult> RunAsync(bool includeStopped)
    {
        var (client, server, error) = await EngineAsync();
        if (server is null)
            return new DockerEngineResult { Available = false, ClientVersion = client, Reason = error };

        var containers = await ContainersAsync(includeStopped, filter: null);

        return new DockerEngineResult
        {
            Available = true,
            ClientVersion = client,
            ServerVersion = server,
            IncludeStopped = includeStopped,
            ContainerCount = containers.Count,
            Containers = containers,
        };
    }

    // ── containers ───────────────────────────────────────────────────────────
    public async Task<DockerPsResult> PsAsync(bool all, string? filter)
    {
        if (await EngineErrorAsync() is { } error) return new DockerPsResult { Available = false, Error = error };

        var containers = await ContainersAsync(all, filter);
        return new DockerPsResult
        {
            All = all,
            Filter = filter,
            Count = containers.Count,
            Running = containers.Count(container => container.State == "running"),
            Containers = containers,
        };
    }

    public async Task<DockerInspectResult> InspectAsync(string container)
    {
        if (string.IsNullOrWhiteSpace(container)) return new DockerInspectResult { Error = "A container name or id is required." };
        if (LooksLikeFlag(container)) return new DockerInspectResult { Error = $"'{container}' is not a container name." };
        if (await EngineErrorAsync() is { } error) return new DockerInspectResult { Available = false, Error = error };

        var (exitCode, _, stdout, stderr, _) = await RunAsync($"inspect {Quote(container)}", 30);
        if (exitCode != 0)
            return new DockerInspectResult
            {
                Error = $"docker inspect failed: {stderr.Trim()}",
                Container = container,
            };

        return new DockerInspectResult
        {
            Container = container,
            Json = Pretty(stdout),
            Note = "Full engine configuration: env, mounts, ports, network, healthcheck, restart policy.",
        };
    }

    public async Task<DockerLogsResult> LogsAsync(string container, int tail, bool timestamps, string? since)
    {
        if (string.IsNullOrWhiteSpace(container)) return new DockerLogsResult { Error = "A container name or id is required." };
        if (LooksLikeFlag(container)) return new DockerLogsResult { Error = $"'{container}' is not a container name." };
        if (await EngineErrorAsync() is { } error) return new DockerLogsResult { Available = false, Error = error };

        if (tail < 1) tail = 200;
        if (tail > 10_000) tail = 10_000;

        var args = $"logs --tail {tail}";
        if (timestamps) args += " --timestamps";
        if (!string.IsNullOrWhiteSpace(since)) args += $" --since {Quote(since!)}";
        args += $" {Quote(container)}";

        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync(args, 45);
        if (timedOut) return new DockerLogsResult { Error = "docker logs timed out." };

        // docker writes container logs on stdout and its own diagnostics on stderr; a stopped
        // container still exits 0, so an error is only reported when there is no output at all.
        var text = string.Concat(stdout, stderr);
        return new DockerLogsResult
        {
            Container = container,
            Tail = tail,
            Timestamps = timestamps,
            Since = since,
            Empty = string.IsNullOrWhiteSpace(text),
            Logs = ProcessRunner.Truncate(text, 32_000),
            Error = exitCode != 0 && string.IsNullOrWhiteSpace(text) ? $"docker logs failed: {stderr.Trim()}" : null,
        };
    }

    public async Task<DockerControlResult> ControlAsync(string action, string container)
    {
        var verb = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (!LifecycleActions.Contains(verb))
            return new DockerControlResult
            {
                Error = $"Unknown action '{action}'. Use one of: {string.Join(", ", LifecycleActions)}.",
            };
        if (string.IsNullOrWhiteSpace(container)) return new DockerControlResult { Error = "A container name or id is required." };
        if (LooksLikeFlag(container)) return new DockerControlResult { Error = $"'{container}' is not a container name." };
        if (await EngineErrorAsync() is { } error) return new DockerControlResult { Available = false, Error = error };

        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync($"{verb} {Quote(container)}", 60);
        if (timedOut)
            return new DockerControlResult { Error = $"docker {verb} timed out (the container may not answer signals)." };
        if (exitCode != 0)
            return new DockerControlResult { Error = $"docker {verb} failed: {stderr.Trim()}", Container = container };

        return new DockerControlResult
        {
            Container = container,
            Action = verb,
            Done = true,
            State = await StateOfAsync(container),
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 1000),
        };
    }

    public async Task<DockerRemoveResult> RemoveAsync(string container, bool force, bool volumes)
    {
        if (string.IsNullOrWhiteSpace(container)) return new DockerRemoveResult { Error = "A container name or id is required." };
        if (LooksLikeFlag(container)) return new DockerRemoveResult { Error = $"'{container}' is not a container name." };
        if (await EngineErrorAsync() is { } error) return new DockerRemoveResult { Available = false, Error = error };

        var args = "rm";
        if (force) args += " --force";
        if (volumes) args += " --volumes";
        args += $" {Quote(container)}";

        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync(args, 60);
        if (timedOut) return new DockerRemoveResult { Error = "docker rm timed out." };
        if (exitCode != 0)
            return new DockerRemoveResult { Error = $"docker rm failed: {stderr.Trim()}", Container = container };

        return new DockerRemoveResult
        {
            Container = container,
            Removed = true,
            Force = force,
            AnonymousVolumesRemoved = volumes,
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 1000),
        };
    }

    public async Task<DockerRunResult> RunContainerAsync(
        string image, string? name, string[]? ports, string[]? env, string[]? volumes,
        string? command, string? network, bool detach, bool removeWhenStopped)
    {
        if (string.IsNullOrWhiteSpace(image))
            return new DockerRunResult { Error = "An image is required, e.g. 'nginx:latest'." };
        if (LooksLikeFlag(image)) return new DockerRunResult { Error = $"'{image}' is not an image reference." };
        if (name is not null && LooksLikeFlag(name)) return new DockerRunResult { Error = $"'{name}' is not a container name." };
        if (await EngineErrorAsync() is { } error) return new DockerRunResult { Available = false, Error = error };

        var args = "run";
        if (detach) args += " -d";
        if (removeWhenStopped) args += " --rm";
        if (!string.IsNullOrWhiteSpace(name)) args += $" --name {Quote(name!)}";
        if (!string.IsNullOrWhiteSpace(network)) args += $" --network {Quote(network!)}";

        foreach (var port in ports ?? [])
            if (!string.IsNullOrWhiteSpace(port)) args += $" -p {Quote(port)}";

        foreach (var variable in env ?? [])
            if (!string.IsNullOrWhiteSpace(variable)) args += $" -e {Quote(variable)}";

        foreach (var mount in volumes ?? [])
            if (!string.IsNullOrWhiteSpace(mount)) args += $" -v {Quote(mount)}";

        args += $" {Quote(image)}";
        if (!string.IsNullOrWhiteSpace(command)) args += $" {command!.Trim()}";

        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync(args, 180);
        if (timedOut)
            return new DockerRunResult { Error = "docker run timed out.", Command = $"docker {args}" };
        if (exitCode != 0)
            return new DockerRunResult { Error = $"docker run failed: {stderr.Trim()}", Command = $"docker {args}" };

        var id = stdout.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();

        return new DockerRunResult
        {
            Started = true,
            Container = name ?? id,
            ContainerId = detach ? id : null,
            Image = image,
            Detached = detach,
            RemoveWhenStopped = removeWhenStopped,
            Ports = ports ?? [],
            Env = env ?? [],
            Volumes = volumes ?? [],
            State = id is null ? null : await StateOfAsync(id),
            Command = $"docker {args}",
            Note = detach ? null : "The command ran to completion (detach=false).",
        };
    }

    // ── images ───────────────────────────────────────────────────────────────
    public async Task<DockerImagesResult> ImagesAsync(string? reference)
    {
        if (await EngineErrorAsync() is { } error) return new DockerImagesResult { Available = false, Error = error };

        // With a reference this inspects one image instead of listing them all.
        if (!string.IsNullOrWhiteSpace(reference))
        {
            if (LooksLikeFlag(reference))
                return new DockerImageInspectResult { Error = $"'{reference}' is not an image reference." };
            var (inspectExit, _, inspectOut, inspectErr, _) = await RunAsync($"image inspect {Quote(reference!)}", 30);
            if (inspectExit != 0)
                return new DockerImageInspectResult
                {
                    Error = $"docker image inspect failed: {inspectErr.Trim()}",
                    Image = reference,
                };
            return new DockerImageInspectResult { Image = reference, Json = Pretty(inspectOut) };
        }

        var (exitCode, _, stdout, stderr, _) = await RunAsync($"images --format {Quote("{{json .}}")}", 30);
        if (exitCode != 0) return new DockerImageListResult { Error = $"docker images failed: {stderr.Trim()}" };

        var images = ReadJsonLines(stdout, element => new DockerImageRow(
            Get(element, "Repository"),
            Get(element, "Tag"),
            Get(element, "ID"),
            Get(element, "Size"),
            Get(element, "CreatedSince")));

        return new DockerImageListResult { Count = images.Count, Images = images };
    }

    public async Task<DockerPullResult> PullAsync(string image)
    {
        if (string.IsNullOrWhiteSpace(image)) return new DockerPullResult { Error = "An image is required, e.g. 'postgres:16'." };
        if (LooksLikeFlag(image)) return new DockerPullResult { Error = $"'{image}' is not an image reference." };
        if (await EngineErrorAsync() is { } error) return new DockerPullResult { Available = false, Error = error };

        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync($"pull {Quote(image)}", 600);
        if (timedOut)
            return new DockerPullResult { Error = "docker pull timed out after 600s (slow network?).", Image = image };
        if (exitCode != 0)
            return new DockerPullResult { Error = $"docker pull failed: {stderr.Trim()}", Image = image };

        var lines = string.Concat(stdout, stderr)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToList();

        return new DockerPullResult
        {
            Image = image,
            Pulled = true,
            Steps = lines.Count,
            Output = ProcessRunner.Truncate(string.Join('\n', lines.TakeLast(12)), 4000),
        };
    }

    public async Task<DockerRemoveImageResult> RemoveImageAsync(string image, bool force)
    {
        if (string.IsNullOrWhiteSpace(image)) return new DockerRemoveImageResult { Error = "An image is required." };
        if (LooksLikeFlag(image)) return new DockerRemoveImageResult { Error = $"'{image}' is not an image reference." };
        if (await EngineErrorAsync() is { } error) return new DockerRemoveImageResult { Available = false, Error = error };

        var args = force ? $"rmi --force {Quote(image)}" : $"rmi {Quote(image)}";
        var (exitCode, _, stdout, stderr, _) = await RunAsync(args, 120);
        if (exitCode != 0)
            return new DockerRemoveImageResult { Error = $"docker rmi failed: {stderr.Trim()}", Image = image };

        return new DockerRemoveImageResult
        {
            Image = image,
            Removed = true,
            Force = force,
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 1000),
        };
    }

    // ── networks / volumes / stats ───────────────────────────────────────────
    public async Task<DockerNetworksResult> NetworksAsync()
    {
        if (await EngineErrorAsync() is { } error) return new DockerNetworksResult { Available = false, Error = error };

        var (exitCode, _, stdout, stderr, _) = await RunAsync($"network ls --format {Quote("{{json .}}")}", 30);
        if (exitCode != 0) return new DockerNetworksResult { Error = $"docker network ls failed: {stderr.Trim()}" };

        var networks = ReadJsonLines(stdout, element => new DockerNetworkRow(
            Get(element, "Name"),
            Get(element, "ID"),
            Get(element, "Driver"),
            Get(element, "Scope")));

        return new DockerNetworksResult { Count = networks.Count, Networks = networks };
    }

    public async Task<DockerVolumesResult> VolumesAsync()
    {
        if (await EngineErrorAsync() is { } error) return new DockerVolumesResult { Available = false, Error = error };

        var (exitCode, _, stdout, stderr, _) = await RunAsync($"volume ls --format {Quote("{{json .}}")}", 30);
        if (exitCode != 0) return new DockerVolumesResult { Error = $"docker volume ls failed: {stderr.Trim()}" };

        var volumes = ReadJsonLines(stdout, element => new DockerVolumeRow(
            Get(element, "Name"),
            Get(element, "Driver"),
            Get(element, "Mountpoint")));

        return new DockerVolumesResult { Count = volumes.Count, Volumes = volumes };
    }

    public async Task<DockerStatsResult> StatsAsync()
    {
        if (await EngineErrorAsync() is { } error) return new DockerStatsResult { Available = false, Error = error };

        var (exitCode, timedOut, stdout, stderr, _) =
            await RunAsync($"stats --no-stream --format {Quote("{{json .}}")}", 45);
        if (timedOut) return new DockerStatsResult { Error = "docker stats timed out." };
        if (exitCode != 0) return new DockerStatsResult { Error = $"docker stats failed: {stderr.Trim()}" };

        var stats = ReadJsonLines(stdout, element => new DockerStatRow(
            Get(element, "Name"),
            Get(element, "CPUPerc"),
            Get(element, "MemUsage"),
            Get(element, "MemPerc"),
            Get(element, "NetIO"),
            Get(element, "BlockIO"),
            Get(element, "PIDs")));

        return new DockerStatsResult
        {
            Count = stats.Count,
            Note = "One-shot sample (docker stats --no-stream).",
            Stats = stats,
        };
    }

    // ── compose ──────────────────────────────────────────────────────────────
    public async Task<DockerComposeResult> ComposeAsync(string action, string? file, string? projectName, string? service)
    {
        var verb = (action ?? string.Empty).Trim().ToLowerInvariant();
        if (!ComposeActions.Contains(verb))
            return new DockerComposeResult
            {
                Error = $"Unknown compose action '{action}'. Use one of: {string.Join(", ", ComposeActions)}.",
            };
        if (await EngineErrorAsync() is { } error) return new DockerComposeResult { Available = false, Error = error };

        var args = "compose";
        if (!string.IsNullOrWhiteSpace(file)) args += $" -f {Quote(file!)}";
        if (!string.IsNullOrWhiteSpace(projectName)) args += $" -p {Quote(projectName!)}";
        args += $" {verb}";
        if (verb == "up" && string.IsNullOrWhiteSpace(service)) args += " -d";
        if (!string.IsNullOrWhiteSpace(service)) args += $" {Quote(service!)}";

        var timeout = verb is "up" or "build" or "pull" ? 600 : 120;
        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync(args, timeout);
        if (timedOut)
            return new DockerComposeResult { Error = $"docker compose {verb} timed out after {timeout}s." };

        var text = string.Concat(stdout, stderr);
        return new DockerComposeResult
        {
            Action = verb,
            File = file,
            Project = projectName,
            Service = service,
            Succeeded = exitCode == 0,
            Command = $"docker {args}",
            Output = ProcessRunner.Truncate(text.Trim(), 12_000),
            Error = exitCode != 0 ? $"docker compose {verb} failed (exit {exitCode})." : null,
        };
    }

    // ── prune ────────────────────────────────────────────────────────────────
    public async Task<DockerPruneResult> PruneAsync(string target, bool confirm)
    {
        var what = (target ?? string.Empty).Trim().ToLowerInvariant();
        if (what is not ("containers" or "images" or "volumes" or "networks" or "system" or "builder"))
            return new DockerPruneResult
            {
                Error = "target must be one of: containers, images, volumes, networks, system, builder.",
            };
        if (!confirm)
            return new DockerPruneResult
            {
                Error = "Prune deletes data that cannot be recovered. Pass confirm=true to proceed.",
                Target = what,
            };

        if (await EngineErrorAsync() is { } error) return new DockerPruneResult { Available = false, Error = error };

        var args = what switch
        {
            "containers" => "container prune -f",
            "images" => "image prune -f",
            "volumes" => "volume prune -f",
            "networks" => "network prune -f",
            "builder" => "builder prune -f",
            _ => "system prune -f",
        };

        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync(args, 180);
        if (timedOut) return new DockerPruneResult { Error = "docker prune timed out." };
        if (exitCode != 0) return new DockerPruneResult { Error = $"docker {args} failed: {stderr.Trim()}" };

        return new DockerPruneResult
        {
            Target = what,
            Command = $"docker {args}",
            Output = ProcessRunner.Truncate((stdout + stderr).Trim(), 4000),
        };
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    private async Task<List<DockerContainerRow>> ContainersAsync(bool all, string? filter)
    {
        var args = all ? "ps -a" : "ps";
        args += $" --format {Quote("{{json .}}")}";
        if (!string.IsNullOrWhiteSpace(filter)) args += $" --filter {Quote(filter!)}";

        var (_, _, stdout, _, _) = await RunAsync(args, 30);
        return ReadJsonLines(stdout, element => new DockerContainerRow(
            Get(element, "ID"),
            Get(element, "Names"),
            Get(element, "Image"),
            Get(element, "State") ?? "unknown",
            Get(element, "Status"),
            Get(element, "Ports"),
            Get(element, "CreatedAt"),
            Get(element, "Labels")));
    }

    private async Task<string?> StateOfAsync(string container)
    {
        var (exitCode, _, stdout, _, _) = await RunAsync($"inspect --format \"{{{{.State.Status}}}}\" {Quote(container)}", 20);
        return exitCode == 0 ? stdout.Trim() : null;
    }

    private async Task<(string? client, string? server, string? error)> EngineAsync()
    {
        var (exitCode, timedOut, stdout, stderr, _) = await RunAsync("version --format \"{{json .}}\"", 20);

        if (timedOut) return (null, null, "docker version timed out (engine starting?).");

        string? client = null, server = null;
        if (exitCode == 0)
        {
            try
            {
                using var document = JsonDocument.Parse(stdout.Trim());
                client = Prop(document.RootElement, "Client", "Version");
                if (document.RootElement.TryGetProperty("Server", out var serverElement) &&
                    serverElement.ValueKind == JsonValueKind.Object)
                    server = serverElement.TryGetProperty("Version", out var version) ? version.GetString() : null;
            }
            catch { /* unparseable */ }
        }

        var error = server is null
            ? exitCode == 0
                ? "Docker client is installed but the engine is not reachable (is Docker Desktop running?)."
                : $"docker is not available: {stderr.Trim()}"
            : null;

        return (client, server, error);
    }

    private async Task<string?> EngineErrorAsync()
    {
        var (_, server, error) = await EngineAsync();
        return server is null ? error : null;
    }

    private static Task<(int exitCode, bool timedOut, string stdout, string stderr, TimeSpan elapsed)>
        RunAsync(string args, int timeoutSeconds) =>
        ProcessRunner.RunAsync("docker", args, Directory.GetCurrentDirectory(), timeoutSeconds);

    /// <summary>A container name or image reference never starts with '-': that is a flag.</summary>
    private static bool LooksLikeFlag(string value) => value.TrimStart().StartsWith('-');

    /// <summary>Wraps a value in double quotes, escaping what the Windows and Unix parsers both accept.</summary>
    private static string Quote(string value) => $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";

    private static List<T> ReadJsonLines<T>(string stdout, Func<JsonElement, T> map)
    {
        var items = new List<T>();
        foreach (var line in stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                using var document = JsonDocument.Parse(line.Trim());
                items.Add(map(document.RootElement));
            }
            catch { /* skip non-JSON line */ }
        }

        return items;
    }

    private static string Pretty(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return ProcessRunner.Truncate(
                JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true }), 32_000);
        }
        catch
        {
            return ProcessRunner.Truncate(json, 32_000);
        }
    }

    private static string? Get(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static string? Prop(JsonElement element, string obj, string name) =>
        element.TryGetProperty(obj, out var child) && child.ValueKind == JsonValueKind.Object &&
        child.TryGetProperty(name, out var value)
            ? value.GetString()
            : null;
}
