namespace Snitch.Docker;

/// <summary>
/// The typed results of the Docker service. Same convention as the git and debugger records: every
/// member nullable, the MCP serializer drops nulls so each branch keeps its wire shape, and a
/// refusal is the record with only <see cref="Available"/> / <see cref="Error"/> set.
/// </summary>
public abstract record DockerResult
{
    public bool? Available { get; init; }
    public string? Error { get; init; }
}

/// <summary>One container as <c>docker ps --format {{json .}}</c> reports it.</summary>
public sealed record DockerContainerRow(
    string? Id, string? Name, string? Image, string? State, string? Status, string? Ports, string? CreatedAt, string? Labels);

public sealed record DockerEngineResult : DockerResult
{
    public string? ClientVersion { get; init; }
    public string? ServerVersion { get; init; }
    public bool? IncludeStopped { get; init; }
    public int? ContainerCount { get; init; }
    public List<DockerContainerRow>? Containers { get; init; }
    public string? Reason { get; init; }
}

public sealed record DockerPsResult : DockerResult
{
    public bool? All { get; init; }
    public string? Filter { get; init; }
    public int? Count { get; init; }
    public int? Running { get; init; }
    public List<DockerContainerRow>? Containers { get; init; }
}

public sealed record DockerInspectResult : DockerResult
{
    public string? Container { get; init; }
    public string? Json { get; init; }
    public string? Note { get; init; }
}

public sealed record DockerLogsResult : DockerResult
{
    public string? Container { get; init; }
    public int? Tail { get; init; }
    public bool? Timestamps { get; init; }
    public string? Since { get; init; }
    public bool? Empty { get; init; }
    public string? Logs { get; init; }
}

public sealed record DockerControlResult : DockerResult
{
    public string? Container { get; init; }
    public string? Action { get; init; }
    public bool? Done { get; init; }
    public string? State { get; init; }
    public string? Output { get; init; }
}

public sealed record DockerRemoveResult : DockerResult
{
    public string? Container { get; init; }
    public bool? Removed { get; init; }
    public bool? Force { get; init; }
    public bool? AnonymousVolumesRemoved { get; init; }
    public string? Output { get; init; }
}

public sealed record DockerRunResult : DockerResult
{
    public bool? Started { get; init; }
    public string? Container { get; init; }
    public string? ContainerId { get; init; }
    public string? Image { get; init; }
    public bool? Detached { get; init; }
    public bool? RemoveWhenStopped { get; init; }
    public string[]? Ports { get; init; }
    public string[]? Env { get; init; }
    public string[]? Volumes { get; init; }
    public string? State { get; init; }
    public string? Command { get; init; }
    public string? Note { get; init; }
}

/// <summary>An image reference inspects one image; no reference lists them all, so the base is shared.</summary>
public record DockerImagesResult : DockerResult;

public sealed record DockerImageInspectResult : DockerImagesResult
{
    public string? Image { get; init; }
    public string? Json { get; init; }
}

public sealed record DockerImageRow(
    string? Repository, string? Tag, string? Id, string? Size, string? CreatedSince);

public sealed record DockerImageListResult : DockerImagesResult
{
    public int? Count { get; init; }
    public List<DockerImageRow>? Images { get; init; }
}

public sealed record DockerPullResult : DockerResult
{
    public string? Image { get; init; }
    public bool? Pulled { get; init; }
    public int? Steps { get; init; }
    public string? Output { get; init; }
}

public sealed record DockerRemoveImageResult : DockerResult
{
    public string? Image { get; init; }
    public bool? Removed { get; init; }
    public bool? Force { get; init; }
    public string? Output { get; init; }
}

public sealed record DockerNetworkRow(string? Name, string? Id, string? Driver, string? Scope);

public sealed record DockerNetworksResult : DockerResult
{
    public int? Count { get; init; }
    public List<DockerNetworkRow>? Networks { get; init; }
}

public sealed record DockerVolumeRow(string? Name, string? Driver, string? Mountpoint);

public sealed record DockerVolumesResult : DockerResult
{
    public int? Count { get; init; }
    public List<DockerVolumeRow>? Volumes { get; init; }
}

public sealed record DockerStatRow(
    string? Container, string? Cpu, string? Memory, string? MemoryPercent, string? Network, string? BlockIo,
    string? Pids);

public sealed record DockerStatsResult : DockerResult
{
    public int? Count { get; init; }
    public string? Note { get; init; }
    public List<DockerStatRow>? Stats { get; init; }
}

public sealed record DockerComposeResult : DockerResult
{
    public string? Action { get; init; }
    public string? File { get; init; }
    public string? Project { get; init; }
    public string? Service { get; init; }
    public bool? Succeeded { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
}

public sealed record DockerPruneResult : DockerResult
{
    public string? Target { get; init; }
    public string? Command { get; init; }
    public string? Output { get; init; }
}
