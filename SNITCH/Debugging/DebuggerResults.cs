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
{    public bool? Installed { get; init; }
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

/// <summary>One breakpoint the adapter reported, verified or not.</summary>
public sealed record DebugBreakpointRow(int? Id, int? Line, string? File, bool? Verified, string? Message);

/// <summary>A breakpoint file that was (re)sent: the report the description embeds and the tool answers.</summary>
public record DebugBreakpointReport : DebugSessionResult
{
    public string? File { get; init; }

    public static DebugBreakpointReport FromError(string message) => new() { Error = message };
}

public sealed record DebugBreakpointSetResult : DebugBreakpointReport
{
    public int? Requested { get; init; }
    public List<DebugBreakpointRow>? Verified { get; init; }
    public List<DebugBreakpointRow>? Unverified { get; init; }
    public List<int>? DataBreakpointLines { get; init; }
}

public sealed record DebugFunctionBreakpointsResult : DebugSessionResult
{
    public int? Requested { get; init; }
    public List<DebugBreakpointRow>? Verified { get; init; }
    public List<DebugBreakpointRow>? Unverified { get; init; }
    public string? Note { get; init; }
}

public sealed record DebugDataBreakpointSite(string File, int Line, string Kind);

public sealed record DebugDataBreakpointSummary(string Member, int Sites);

public sealed record DebugDataBreakpointsResult : DebugSessionResult
{
    public string? Member { get; init; }
    public string? Symbol { get; init; }
    public List<DebugDataBreakpointSite>? Sites { get; init; }
    public int? Count { get; init; }
    public List<DebugBreakpointReport>? Breakpoints { get; init; }
    public string[]? Cleared { get; init; }
    public string? Note { get; init; }
}

/// <summary>The stopped exception: the adapter's info, or the "not stopped on one" explanation.</summary>
public record DebugExceptionPayload
{
    public bool? Available { get; init; }
    public string? Reason { get; init; }
    public string? Id { get; init; }
    public string? Description { get; init; }
    public string? BreakMode { get; init; }
    public string? Type { get; init; }
    public string? FullTypeName { get; init; }
    public string? Message { get; init; }
    public System.Text.Json.JsonElement? Details { get; init; }
}

public sealed record DebugExceptionSettings(string[]? Filters, string[]? ExceptionTypes);

public sealed record DebugExceptionBreakpointRow(bool? Verified, string? Message);

public sealed record DebugExceptionBreakpointsResult : DebugSessionResult
{
    public string? State { get; init; }
    public DebugExceptionPayload? Exception { get; init; }
    public DebugExceptionSettings? Configured { get; init; }
    public string[]? Filters { get; init; }
    public string[]? ExceptionTypes { get; init; }
    public List<DebugExceptionBreakpointRow>? Breakpoints { get; init; }
    public string? Note { get; init; }
}

/// <summary>The session as the debugger describes it after a launch, attach, stop or step.</summary>
public sealed record DebugDescription : DebugSessionResult
{
    public string? Mode { get; init; }
    public string? Program { get; init; }
    public int? ProcessId { get; init; }
    public string? State { get; init; }
    public int? StoppedThreadId { get; init; }
    public string? StopReason { get; init; }
    public string? StopLocation { get; init; }
    public List<DebugBreakpointReport>? Breakpoints { get; init; }
    public List<string>? FunctionBreakpoints { get; init; }
    public List<DebugDataBreakpointSummary>? DataBreakpoints { get; init; }
    public DebugExceptionSettings? ExceptionBreakpoints { get; init; }
    public int? HitConditionSkips { get; init; }
    public int? ExceptionTypeSkips { get; init; }
    public DebugExceptionPayload? Exception { get; init; }
    public string[]? Output { get; init; }
    public string[]? Stderr { get; init; }
    public string? Note { get; init; }
}

public sealed record DebugThreadRow(int? Id, string? Name, bool? Stopped);

public sealed record DebugThreadsResult : DebugSessionResult
{
    public string? State { get; init; }
    public int? StoppedThreadId { get; init; }
    public int? Count { get; init; }
    public List<DebugThreadRow>? Threads { get; init; }
}

public sealed record DebugFrameRow(int? Id, string? Name, string? File, int? Line, int? Column, string? Location);

public sealed record DebugStackResult : DebugSessionResult
{
    public int? ThreadId { get; init; }
    public int? Count { get; init; }
    public List<DebugFrameRow>? Frames { get; init; }
}

public sealed record DebugVariableRow(
    string? Name, string? Value, string? Type, bool? Expandable, List<DebugVariableRow>? Children);

public sealed record DebugVariablesResult : DebugSessionResult
{
    public int? FrameId { get; init; }
    public string? Scope { get; init; }
    public List<string>? Available { get; init; }
    public int? Count { get; init; }
    public List<DebugVariableRow>? Variables { get; init; }
}

public sealed record DebugEvaluateResult : DebugSessionResult
{
    public string? Expression { get; init; }
    public bool? Assigned { get; init; }
    public string? NewValue { get; init; }
    public string? Result { get; init; }
    public string? Type { get; init; }
    public int? FrameId { get; init; }
    public bool? Expandable { get; init; }
    public List<DebugVariableRow>? Variables { get; init; }
    public string? Note { get; init; }
}

public sealed record DebugBuildResult : DebugResult
{
    public bool? Rebuilt { get; init; }
    public string? Project { get; init; }
    public string? Configuration { get; init; }
    public int? ExitCode { get; init; }
    public List<string>? Output { get; init; }
}

/// <summary>One breakpoint set the restart re-applied: what it asked for and what the adapter took.</summary>
public sealed record DebugRestartStep
{
    public string? Kind { get; init; }
    public int? Requested { get; init; }
    public int? Verified { get; init; }
    public int? Unverified { get; init; }
    public string[]? Filters { get; init; }
    public string[]? ExceptionTypes { get; init; }
    public string? Note { get; init; }
    public string? Error { get; init; }
}

public sealed record DebugRestartResult : DebugSessionResult
{
    public bool? Restarted { get; init; }
    public string? PreviousSessionId { get; init; }
    public DebugBuildResult? Build { get; init; }
    public List<DebugRestartStep>? Reapplied { get; init; }
    public DebugDescription? Session { get; init; }
    public string? Note { get; init; }
}
