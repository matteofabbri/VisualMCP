namespace Snitch.Languages.CSharp.Testing;

/// <summary>One answer of the continuous-testing loop: its state, or one run's result.</summary>
public abstract record ContinuousTestingResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

public sealed record ContinuousTestingLoopResult : ContinuousTestingResult
{
    public bool? Running { get; init; }
    public int? IntervalSeconds { get; init; }
    public string? ProjectName { get; init; }
    public string? Filter { get; init; }
    public int? Runs { get; init; }
}

public sealed record ContinuousTestingStatusResult : ContinuousTestingResult
{
    public bool? Running { get; init; }
    public int? IntervalSeconds { get; init; }
    public int? WatchedFiles { get; init; }
    public int? Runs { get; init; }
    public string? LastRunUtc { get; init; }
    public long? LastRunMs { get; init; }
    public int? LastPassed { get; init; }
    public int? LastFailed { get; init; }
    public List<string>? LastFailures { get; init; }
    public string? LastError { get; init; }
}

public sealed record ContinuousTestingRunResult : ContinuousTestingResult
{
    public bool? Ran { get; init; }
    public string? Project { get; init; }
    public string? Filter { get; init; }
    public int? Passed { get; init; }
    public int? Failed { get; init; }
    public int? Skipped { get; init; }
    public int? Tests { get; init; }
    public List<string>? Failures { get; init; }
    public long? ElapsedMs { get; init; }
    public bool? Running { get; init; }
}
