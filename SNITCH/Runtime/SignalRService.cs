using System.ComponentModel;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace Snitch.Runtime;

public interface ISignalRService
{
    Task<SignalRConnectResult> SignalRConnect(string hubUrl, string? headersJson, int timeoutSeconds);
    Task<SignalRDisconnectResult> SignalRDisconnect(string sessionId);
    Task<SignalRSubscribeResult> SignalRSubscribe(string sessionId, string methodName, int paramCount);
    Task<SignalREventsResult> SignalREvents(string sessionId, int waitMs, int maxEvents);
    Task<SignalRInvokeResult> SignalRInvoke(string sessionId, string methodName, string? argsJson, bool hasReturnValue);
    Task<SignalRLogsResult> SignalRLogs(string sessionId);
    Task<SignalRSessionsResult> SignalRListSessions();
}

public sealed class SignalRService : ISignalRService
{
    private readonly ISignalRSessionService Sessions;
    public SignalRService(ISignalRSessionService sessions) => Sessions = sessions;

    // ── Connect / disconnect ─────────────────────────────────────────────────

    public async Task<SignalRConnectResult> SignalRConnect(
        [Description("Full URL of the SignalR hub endpoint, e.g. https://localhost:5001/chatHub.")] string hubUrl,
        [Description("Optional JSON object of HTTP headers added during negotiation, e.g. {\"Authorization\":\"Bearer eyJ…\"}.")] string? headersJson = null,
        [Description("Connection timeout in seconds (default 10).")] int timeoutSeconds = 10)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 120)));
        try
        {
            var builder = new HubConnectionBuilder()
                .WithUrl(hubUrl, opts =>
                {
                    opts.HttpMessageHandlerFactory = _ => new HttpClientHandler
                    {
                        ServerCertificateCustomValidationCallback =
                            HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
                    };

                    if (!string.IsNullOrWhiteSpace(headersJson))
                    {
                        var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(headersJson);
                        if (headers is not null)
                            foreach (var (k, v) in headers)
                                opts.Headers[k] = v;
                    }
                })
                .WithAutomaticReconnect();

            var conn = builder.Build();
            await conn.StartAsync(cts.Token);

            var sessionId = Sessions.AddSession(conn);
            return new SignalRConnectResult
            {
                SessionId = sessionId,
                ConnectionId = conn.ConnectionId,
                State = conn.State.ToString(),
                Hub = hubUrl,
            };
        }
        catch (OperationCanceledException)
        {
            return new SignalRConnectResult { Error = $"Connection timed out after {timeoutSeconds}s." };
        }
        catch (Exception ex)
        {
            return new SignalRConnectResult { Error = ex.Message };
        }
    }

    public async Task<SignalRDisconnectResult> SignalRDisconnect(
        [Description("Session ID returned by signalr_connect.")] string sessionId)
    {
        var removed = await Sessions.RemoveAsync(sessionId);
        return removed
            ? new SignalRDisconnectResult { Disconnected = true, SessionId = sessionId }
            : new SignalRDisconnectResult
            {
                Error = $"Session '{sessionId}' not found. Active sessions: [{string.Join(", ", Sessions.ListIds())}]",
                SessionId = sessionId,
            };
    }

    // ── Subscribe / events ───────────────────────────────────────────────────

    public Task<SignalRSubscribeResult> SignalRSubscribe(
        [Description("Session ID returned by signalr_connect.")] string sessionId,
        [Description("Hub method name to listen for, e.g. 'ReceiveMessage' or 'OnOrderUpdated'.")] string methodName,
        [Description("Number of parameters the server sends (1–4, default 1). Each parameter is captured as a JSON value.")] int paramCount = 1)
    {
        var session = Sessions.Get(sessionId);
        if (session is null)
            return Task.FromResult(new SignalRSubscribeResult { Error = $"Session '{sessionId}' not found." });

        IDisposable sub = paramCount switch
        {
            0 => session.Connection.On(methodName, () =>
                    session.Events.Enqueue(new SignalREvent(methodName, [], DateTimeOffset.UtcNow))),
            2 => session.Connection.On<JsonElement, JsonElement>(methodName, (a1, a2) =>
                    session.Events.Enqueue(new SignalREvent(methodName, [a1, a2], DateTimeOffset.UtcNow))),
            3 => session.Connection.On<JsonElement, JsonElement, JsonElement>(methodName, (a1, a2, a3) =>
                    session.Events.Enqueue(new SignalREvent(methodName, [a1, a2, a3], DateTimeOffset.UtcNow))),
            4 => session.Connection.On<JsonElement, JsonElement, JsonElement, JsonElement>(methodName, (a1, a2, a3, a4) =>
                    session.Events.Enqueue(new SignalREvent(methodName, [a1, a2, a3, a4], DateTimeOffset.UtcNow))),
            _ => session.Connection.On<JsonElement>(methodName, arg =>  // default: 1 param
                    session.Events.Enqueue(new SignalREvent(methodName, [arg], DateTimeOffset.UtcNow))),
        };

        session.AddSubscription(sub);
        return Task.FromResult(new SignalRSubscribeResult { Subscribed = methodName, ParamCount = paramCount, SessionId = sessionId });
    }

    public async Task<SignalREventsResult> SignalREvents(
        [Description("Session ID returned by signalr_connect.")] string sessionId,
        [Description("Milliseconds to wait for the first event before returning (default 500, max 10 000). Pass 0 to return immediately.")] int waitMs = 500,
        [Description("Maximum number of events to dequeue and return (default 50).")] int maxEvents = 50)
    {
        var session = Sessions.Get(sessionId);
        if (session is null)
            return new SignalREventsResult { Error = $"Session '{sessionId}' not found." };

        waitMs = Math.Clamp(waitMs, 0, 10_000);

        if (waitMs > 0 && session.Events.IsEmpty)
            await Task.Delay(waitMs);

        var events = new List<SignalREvent>(maxEvents);
        while (events.Count < maxEvents && session.Events.TryDequeue(out var e))
            events.Add(e);

        return new SignalREventsResult { SessionId = sessionId, EventCount = events.Count, Events = events };
    }

    // ── Invoke ───────────────────────────────────────────────────────────────

    public async Task<SignalRInvokeResult> SignalRInvoke(
        [Description("Session ID returned by signalr_connect.")] string sessionId,
        [Description("Hub method name to call, e.g. 'SendMessage' or 'JoinGroup'.")] string methodName,
        [Description("Optional JSON array of arguments, e.g. [\"roomA\", \"hello world\"]. Omit for no-argument methods.")] string? argsJson = null,
        [Description("Whether the hub method returns a value (default true). Set to false for fire-and-forget (SendAsync).")] bool hasReturnValue = true)
    {
        var session = Sessions.Get(sessionId);
        if (session is null)
            return new SignalRInvokeResult { Error = $"Session '{sessionId}' not found." };

        object?[] args = [];
        if (!string.IsNullOrWhiteSpace(argsJson))
        {
            try
            {
                var elements = JsonSerializer.Deserialize<JsonElement[]>(argsJson);
                args = elements?.Cast<object?>().ToArray() ?? [];
            }
            catch (JsonException ex)
            {
                return new SignalRInvokeResult { Error = $"Invalid argsJson: {ex.Message}" };
            }
        }

        try
        {
            if (hasReturnValue)
            {
                var result = await session.Connection.InvokeCoreAsync<object>(methodName, args);
                return new SignalRInvokeResult
                {
                    Method = methodName,
                    Result = result is null ? null : JsonSerializer.SerializeToElement(result),
                    SessionId = sessionId,
                };
            }

            await session.Connection.SendCoreAsync(methodName, args);
            return new SignalRInvokeResult { Method = methodName, Sent = true, SessionId = sessionId };
        }
        catch (Exception ex)
        {
            return new SignalRInvokeResult { Error = ex.Message };
        }
    }

    // ── Diagnostics ──────────────────────────────────────────────────────────

    public Task<SignalRLogsResult> SignalRLogs(
        [Description("Session ID returned by signalr_connect.")] string sessionId)
    {
        var session = Sessions.Get(sessionId);
        if (session is null)
            return Task.FromResult(new SignalRLogsResult { Error = $"Session '{sessionId}' not found." });

        var logs = new List<string>();
        while (session.Logs.TryDequeue(out var l)) logs.Add(l);
        return Task.FromResult(new SignalRLogsResult { SessionId = sessionId, Logs = logs });
    }

    public Task<SignalRSessionsResult> SignalRListSessions()
    {
        var ids = Sessions.ListIds();
        var sessions = ids.Select(id =>
        {
            var s = Sessions.Get(id);
            return s is null ? null : new SignalRSessionRow(id, s.Connection.State.ToString());
        }).OfType<SignalRSessionRow>().ToList();

        return Task.FromResult(new SignalRSessionsResult { Count = sessions.Count, Sessions = sessions });
    }
}
