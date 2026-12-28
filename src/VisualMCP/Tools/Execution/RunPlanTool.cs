using System.ComponentModel;
using ModelContextProtocol.Server;
using VisualMCP.Execution;

namespace VisualMCP.Tools.Execution;

[McpServerToolType]
public static class RunPlanTool
{
    [McpServerTool(Name = "run_plan"), Description(
        "Run a whole workflow inside the server, with no model in the loop: a dependency graph of steps " +
        "executed natively, concurrently where the graph allows it, in ONE round trip instead of one call " +
        "per step. A step is either { kind: 'tool', tool: '<any tool name>', arguments: { ... } }, which " +
        "invokes that VisualMCP tool in-process with the same argument names its schema uses, or " +
        "{ kind: 'command', command, shell } for a shell command. To try a program for real in the same call: " +
        "{ kind: 'container', arguments: <docker_run's>, readyUrl } starts a disposable container, " +
        "{ kind: 'service', command, environment, readyUrl } starts a program and goes on when it answers, " +
        "{ kind: 'http', url, expectStatus, expect: [texts] } checks it. Services and containers are ALWAYS stopped and " +
        "removed at the end, also after a failure; 'finally': true marks extra cleanup steps, and '${scratch}' is a " +
        "temporary folder deleted at the end (e.g. dotnet build --artifacts-path ${scratch}, so a running app's files " +
        "are not touched). Never start and stop those by hand over several calls. Per step you may also set id, dependsOn " +
        "(ids), paths (the files/dirs it writes: two steps whose paths overlap never run at the same time, " +
        "which is what makes parallel edits safe), forEach + as (fan one step out over a list, with '${item}' " +
        "substituted), timeoutSeconds, continueOnError and expect (texts the output must contain). " +
        "The plan is validated before anything runs: a duplicate id, an unknown tool, an unknown dependency " +
        "or a cycle rejects the whole plan and nothing executes. A failed step skips the steps that depend " +
        "on it; onFailure='stop' (default) also stops starting unrelated ones, 'continue' runs them anyway. " +
        "The report aggregates every step's status, timing, exit code, error and output (per-step budget: " +
        "outputChars, default 4000). " +
        "Use this INSTEAD of several run_command or tool calls whenever you already know the steps: a " +
        "build, then tests and a coverage run that depend on it, a changelog check and a git diff that do " +
        "not — all in one call, with no background job to start and no sleep to poll it, because run_plan " +
        "returns only when every step has finished. Use it too INSTEAD of issuing the same tool call N times " +
        "by hand, or handing a mechanical fan-out to subagents — one simplify_code step per document, one " +
        "inspect_code step per project, then a build that depends on all of them. Do NOT use it for steps that need judgement between " +
        "them: that is still a job for the model.")]
    public static Task<object> RunPlan(
        IPlanExecutionService plans,
        [Description("The plan: { name, steps: [...], maxConcurrency, onFailure, outputChars }.")] PlanSpec plan,
        CancellationToken cancellationToken)
        => plans.RunAsync(plan, cancellationToken);

    [McpServerTool(Name = "run_steps"), Description(
        "Same tool as run_plan, under a name that says what it does: run several known steps — build, tests, " +
        "checks, any VisualMCP tool or shell command — in ONE call, concurrently where they do not depend on each " +
        "other, and return when all of them are done. Use it INSTEAD of several run_command calls, a script that " +
        "chains commands, or a background job polled with sleeps. Takes exactly run_plan's plan.")]
    public static Task<object> RunSteps(
        IPlanExecutionService plans,
        [Description("The plan: { name, steps: [...], maxConcurrency, onFailure, outputChars } — see run_plan.")] PlanSpec plan,
        CancellationToken cancellationToken)
        => plans.RunAsync(plan, cancellationToken);
}
