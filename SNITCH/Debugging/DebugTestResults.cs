namespace Snitch.Debugging;

/// <summary>
/// What <c>debug_test</c> reports: the attached test host, or the reason there is none. The start record
/// carries the session the debug_* tools then answer on; the output record is what the host printed.
/// </summary>
public sealed record DebugTestStartResult : DebugSessionResult
{
    public int? TestProcessId { get; init; }
    public string? Project { get; init; }
    public string? Filter { get; init; }
    public DebugDescription? Attach { get; init; }
    public List<DebugBreakpointReport>? Breakpoints { get; init; }
    public DebugDescription? Continued { get; init; }
    public string? State { get; init; }
    public string? StopLocation { get; init; }
    public List<string>? Output { get; init; }
    public string? Note { get; init; }
}

/// <summary>What the test host printed so far, and whether it is still running.</summary>
public sealed record DebugTestOutputResult : DebugSessionResult
{
    public bool? Running { get; init; }
    public int? ExitCode { get; init; }
    public List<string>? Lines { get; init; }
}
