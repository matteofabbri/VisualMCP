namespace Snitch.Debugging;

/// <summary>
/// The typed results of the debugger service. Same convention as the git records: every member
/// nullable, the MCP serializer drops nulls so each branch keeps its wire shape, and a refusal is
/// the record with only <see cref="Error"/> (plus the session it names) set.
/// </summary>
public abstract record DebugResult
{
    public string? Error { get; init; }
}

/// <summary>The shape every session-scoped refusal answers with.</summary>
public record DebugSessionResult : DebugResult
{
    public string? SessionId { get; init; }
    public string? Hint { get; init; }

    public static DebugSessionResult FromError(string sessionId, string message) =>
        new() { Error = message, SessionId = sessionId };
}

public sealed record DebugStatusResult : DebugResult
{
    public bool? Installed { get; init; }
    public string? Path { get; init; }
    public string? ToolsDirectory { get; init; }
    public string? EnvironmentVariable { get; init; }
    public string? Next { get; init; }
}

public sealed record DebugInstallResult : DebugResult
{
    public bool? Installed { get; init; }
    public bool? AlreadyPresent { get; init; }
    public string? Version { get; init; }
    public string? Path { get; init; }
    public string? Asset { get; init; }
    public int? StatusCode { get; init; }
    public string? Note { get; init; }
    public string? Hint { get; init; }
}

public sealed record DebugSessionRow(
    string SessionId, string? Mode, string? Program, int? ProcessId, string? State, bool? Alive,
    int? StoppedThreadId, string? StopReason, string? StopLocation,
    List<string>? BreakpointFiles, List<string>? FunctionBreakpoints, List<string>? DataBreakpoints,
    DateTimeOffset? StartedAt);

public sealed record DebugSessionsResult : DebugResult
{
    public int? Count { get; init; }
    public List<DebugSessionRow>? Sessions { get; init; }
    public string? Adapter { get; init; }
    public string? Note { get; init; }

    public static DebugSessionsResult FromError(string message) => new() { Error = message };
}

public sealed record DebugOutputResult : DebugSessionResult
{
    public string? State { get; init; }
    public string[]? Lines { get; init; }
    public string[]? Stderr { get; init; }
}

public sealed record DebugTerminateResult : DebugSessionResult
{
    public bool? Terminated { get; init; }
    public string? Program { get; init; }
    public string? LastState { get; init; }
    public string[]? Output { get; init; }
}
