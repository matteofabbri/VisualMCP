using System.Text.Json;

namespace Snitch.Runtime;

/// <summary>
/// The typed results of the SignalR service. Same convention as the other families: every member
/// nullable, the MCP serializer drops nulls so each branch keeps its wire shape, and a refusal is the
/// record with only <see cref="Error"/> set.
/// </summary>
public abstract record SignalRResult
{
    public string? Error { get; init; }
}

/// <summary>One server-pushed message: the hub method, its arguments as the adapter captured them, and when.</summary>
public sealed record SignalREvent(string Method, object[] Args, DateTimeOffset Ts);

public sealed record SignalRConnectResult : SignalRResult
{
    public string? SessionId { get; init; }
    public string? ConnectionId { get; init; }
    public string? State { get; init; }
    public string? Hub { get; init; }
}

public sealed record SignalRDisconnectResult : SignalRResult
{
    public bool? Disconnected { get; init; }
    public string? SessionId { get; init; }
}

public sealed record SignalRSubscribeResult : SignalRResult
{
    public string? Subscribed { get; init; }
    public int? ParamCount { get; init; }
    public string? SessionId { get; init; }
}

public sealed record SignalREventsResult : SignalRResult
{
    public string? SessionId { get; init; }
    public int? EventCount { get; init; }
    public List<SignalREvent>? Events { get; init; }
}

public sealed record SignalRInvokeResult : SignalRResult
{
    public string? Method { get; init; }
    public JsonElement? Result { get; init; }
    public bool? Sent { get; init; }
    public string? SessionId { get; init; }
}

public sealed record SignalRLogsResult : SignalRResult
{
    public string? SessionId { get; init; }
    public List<string>? Logs { get; init; }
}

public sealed record SignalRSessionRow(string SessionId, string State);

public sealed record SignalRSessionsResult : SignalRResult
{
    public int? Count { get; init; }
    public List<SignalRSessionRow>? Sessions { get; init; }
}
