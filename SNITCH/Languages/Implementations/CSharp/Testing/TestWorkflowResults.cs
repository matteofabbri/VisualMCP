namespace Snitch.Languages.CSharp.Testing;

/// <summary>
/// One answer of the test workflow: a run, the tests that reach a symbol, a generated test class or the
/// impact of a change. Every operation can refuse, so a refusal is a record of this family too.
/// </summary>
public abstract record TestWorkflowResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
    public string? Record { get; init; }
}

/// <summary>A refusal, with the extra lists a specific action can add (examples, candidate symbols).</summary>
public sealed record TestWorkflowFailure : TestWorkflowResult
{
    public List<string>? Examples { get; init; }
    public List<string>? Candidates { get; init; }
}

public sealed record TestFailureMessage(string Test, string Message);

public sealed record TestRunResult : TestWorkflowResult
{
    public string? Project { get; init; }
    public string? Filter { get; init; }
    public string? Why { get; init; }
    public bool? TimedOut { get; init; }
    public int? ExitCode { get; init; }
    public bool? Succeeded { get; init; }
    public bool? Ran { get; init; }
    public int? Passed { get; init; }
    public int? Failed { get; init; }
    public List<string>? FailedTests { get; init; }
    public List<TestFailureMessage>? FailureMessages { get; init; }
    public string? Output { get; init; }
    public string? Stderr { get; init; }
}

public sealed record TestRerunResult : TestWorkflowResult
{
    public string? Verdict { get; init; }
    public List<TestWorkflowResult>? Projects { get; init; }
}

public sealed record CoveringTestRow(string Test, string? Kind, string? File, int? Line);

public sealed record CoveringTestsResult : TestWorkflowResult
{
    public string? Symbol { get; init; }
    public string? Kind { get; init; }
    public List<CoveringTestRow>? CoveringTests { get; init; }
    public int? Count { get; init; }
    public List<string>? Candidates { get; init; }
}

public sealed record GeneratedTestCompilerSummary(int Before, int After);

public sealed record TestGenerationResult : TestWorkflowResult
{
    public string? Generated { get; init; }
    public string? Type { get; init; }
    public string? TestProject { get; init; }
    public string? File { get; init; }
    public int? Tests { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public GeneratedTestCompilerSummary? CompilerErrors { get; init; }
    public bool? Refused { get; init; }
    public int? Before { get; init; }
    public int? After { get; init; }
    public int? Added { get; init; }
    public List<string>? Errors { get; init; }
}

public sealed record CoveringTestRunResult : TestWorkflowResult
{
    public string? Symbol { get; init; }
    public List<string>? Tests { get; init; }
    public string? Filter { get; init; }
    public TestWorkflowResult? Run { get; init; }
}

public sealed record ImpactTestRow(string Test, string? Project, string? File, int? Line, string? Via);

public sealed record TestImpactResult : TestWorkflowResult
{
    public string? BaseRef { get; init; }
    public int? ChangedFiles { get; init; }
    public List<string>? ChangedCSharpFiles { get; init; }
    public List<string>? NotInSolution { get; init; }
    public int? SymbolsScanned { get; init; }
    public List<ImpactTestRow>? CoveringTests { get; init; }
    public int? Count { get; init; }
    public string? Filter { get; init; }
    public string? RunCommand { get; init; }
}
