using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Snitch;
using Snitch.Docker;
using Snitch.Execution;
using VisualMCP.Execution;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The steps that try a program for real — service, container, http — and the promise they come with: whatever
/// happens, the plan leaves nothing running and nothing on disk.
/// </summary>
public sealed class PlanLiveStepsTests
{
    // Both lines work in PowerShell and in bash.
    private const string LongRunning = "echo up\nsleep 120";

    [Fact]
    public async Task AServiceIsReadyBeforeItsDependantsAndIsStoppedAtTheEnd()
    {
        var report = await Run(
            Service("app", LongRunning, readyText: "up"),
            Command("use", "echo used", dependsOn: ["app"]));

        Assert.Equal("ok", report.GetProperty("verdict").GetString());
        Assert.Equal("ok", Step(report, "use").GetProperty("status").GetString());
        AssertGone(Step(report, "app"));
        Assert.True(report.GetProperty("services")[0].GetProperty("stopped").GetBoolean());
    }

    [Fact]
    public async Task AFailureStillStopsTheServiceAndRunsTheFinallySteps()
    {
        var report = await Run(
            Service("app", LongRunning, readyText: "up"),
            Command("bad", "exit 3", dependsOn: ["app"]),
            Command("after", "echo never", dependsOn: ["bad"]),
            new PlanStepSpec { Id = "clean", Kind = "command", Command = "echo cleaned", Finally = true });

        Assert.Equal("failed", report.GetProperty("verdict").GetString());
        Assert.Equal("skipped", Step(report, "after").GetProperty("status").GetString());
        Assert.Equal("ok", Step(report, "clean").GetProperty("status").GetString());
        AssertGone(Step(report, "app"));
        // Something failed, so what the program printed is part of the answer.
        Assert.Contains("up", report.GetProperty("services")[0].GetProperty("output").GetString());
    }

    [Fact]
    public async Task CancellingTheCallStopsTheCommandAndTheServiceAndStillCleansUp()
    {
        var marker = Path.Combine(Path.GetTempPath(), $"vmcp-test-{Guid.NewGuid():N}.txt");
        using var cancel = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        var run = Execute(cancel.Token,
            Service("app", LongRunning, readyText: "up"),
            Command("slow", "sleep 100", dependsOn: ["app"]),
            new PlanStepSpec { Id = "clean", Kind = "command", Command = $"echo done > \"{marker}\"", Finally = true });
        cancel.CancelAfter(TimeSpan.FromSeconds(4));

        var report = await run;
        try
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"the plan went on for {clock.Elapsed}.");
            Assert.Equal("failed", report.GetProperty("verdict").GetString());
            Assert.True(report.GetProperty("services")[0].GetProperty("stopped").GetBoolean());
            Assert.True(File.Exists(marker), "the finally step did not run.");
        }
        finally
        {
            File.Delete(marker);
        }
    }

    [Fact]
    public async Task AServiceThatExitsOrNeverGetsReadyFails()
    {
        var exited = await Run(Service("app", "echo broken\nexit 4", readyText: "never printed"));
        Assert.Contains("exited with code 4", Step(exited, "app").GetProperty("error").GetString());
        Assert.Contains("broken", exited.GetProperty("services")[0].GetProperty("output").GetString());

        var slow = await Run(Service("app", LongRunning, readyText: "never printed", timeoutSeconds: 2));
        Assert.Contains("not ready after 2s", Step(slow, "app").GetProperty("error").GetString());
        Assert.True(slow.GetProperty("services")[0].GetProperty("stopped").GetBoolean());
    }

    [Fact]
    public async Task AServiceDoesNotMistakeAnotherProgramForItself()
    {
        using var other = new Site();

        var report = await Run(new PlanStepSpec { Id = "app", Kind = "service", Command = LongRunning, ReadyUrl = other.Url });

        Assert.Contains("already in use", Step(report, "app").GetProperty("error").GetString());
        Assert.False(report.TryGetProperty("services", out var services) && services.ValueKind == JsonValueKind.Array); // nothing was started
    }

    [Fact]
    public async Task HttpStepsCheckTheStatusTheTextAndTheHost()
    {
        using var site = new Site();
        var report = await Run(
            Http("home", site.Url, expect: ["héllo"]),
            Http("wrong-text", site.Url, expect: ["goodbye"]),
            Http("missing", site.Url + "missing"),
            Http("missing-expected", site.Url + "missing", status: 404),
            Http("subdomain", site.Url.Replace("localhost", "shop.localhost"), expect: ["host=shop.localhost"]));

        Assert.Equal("ok", Step(report, "home").GetProperty("status").GetString());
        Assert.Equal("the output does not contain 'goodbye'", Step(report, "wrong-text").GetProperty("error").GetString());
        Assert.Equal("HTTP 404", Step(report, "missing").GetProperty("error").GetString());
        Assert.Equal("ok", Step(report, "missing-expected").GetProperty("status").GetString());
        Assert.Equal("ok", Step(report, "subdomain").GetProperty("status").GetString());
    }

    [Fact]
    public async Task AContainerIsRemovedEvenWhenALaterStepFails()
    {
        var docker = new FakeDocker();
        var report = await Execute(CancellationToken.None, docker,
            Container("db", """{"image":"postgres:16","ports":["15432:5432"]}""", readyText: "ready to accept"),
            Command("bad", "exit 1", dependsOn: ["db"]));

        Assert.Equal("ok", Step(report, "db").GetProperty("status").GetString());
        Assert.Equal(["docker_run", "docker_logs", "docker_rm"], docker.Calls.Select(c => c.Tool).Distinct());
        var run = docker.Calls.Single(c => c.Tool == "docker_run").Arguments;
        Assert.True(run.GetProperty("removeWhenStopped").GetBoolean());
        Assert.StartsWith("visualmcp-", run.GetProperty("name").GetString());
        Assert.Equal("abc123", docker.Calls.Single(c => c.Tool == "docker_rm").Arguments.GetProperty("container").GetString());
    }

    [Fact]
    public async Task AFailedDockerRunNeverRemovesAContainerNamedByTheCaller()
    {
        var docker = new FakeDocker { Fails = true };
        var report = await Execute(CancellationToken.None, docker,
            Container("mine", """{"image":"postgres:16","name":"my-database"}""", readyText: "x"));

        Assert.Equal("name already in use", Step(report, "mine").GetProperty("error").GetString());
        Assert.DoesNotContain(docker.Calls, c => c.Tool == "docker_rm");
    }

    [Fact]
    public async Task TheScratchFolderExistsDuringThePlanAndNotAfter()
    {
        var report = await Run(
            Command("write", "echo hi > \"${scratch}/file.txt\""),
            Command("read", "cat \"${scratch}/file.txt\"", dependsOn: ["write"], expect: ["hi"]));

        Assert.Equal("ok", report.GetProperty("verdict").GetString());
        var scratch = report.GetProperty("scratch");
        Assert.True(scratch.GetProperty("deleted").GetBoolean());
        Assert.False(Directory.Exists(scratch.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task EnvironmentAndExpectApplyToCommands()
    {
        var print = OperatingSystem.IsWindows() ? "echo $env:VMCP_TEST" : "echo $VMCP_TEST";
        var report = await Run(
            new PlanStepSpec { Id = "env", Kind = "command", Command = print, Environment = new() { ["VMCP_TEST"] = "blue" }, Expect = ["blue"] },
            Command("absent", "echo red", expect: ["blue"]));

        Assert.Equal("ok", Step(report, "env").GetProperty("status").GetString());
        Assert.Equal("failed", Step(report, "absent").GetProperty("status").GetString());
    }

    /// <summary>The typed results are PascalCase in C#: a plan that looked for "error" in them missed every failure.</summary>
    [Fact]
    public async Task ATypedFailureOfAToolIsAFailedStep()
    {
        async Task<string?> Status(object answer)
        {
            var report = await Execute(CancellationToken.None, new FakeDocker { Answer = answer }, new PlanStepSpec { Id = "a", Kind = "tool", Tool = "any" });
            return Step(report, "a").GetProperty("status").GetString();
        }

        Assert.Equal("failed", await Status(new DockerRunResult { Error = "no engine" }));
        Assert.Equal("failed", await Status(new BuildProjectResult { Succeeded = false }));
        Assert.Equal("failed", await Status(new { summary = new { outcome = "Failed" } }));
        Assert.Equal("ok", await Status(new BuildProjectResult { Succeeded = true }));
        Assert.Equal("ok", await Status(new { summary = new { outcome = "Passed" } }));
    }

    [Theory]
    [InlineData("""{"kind":"service","command":"x"}""", "readyUrl")]
    [InlineData("""{"kind":"service","readyPort":1}""", "command")]
    [InlineData("""{"kind":"container","arguments":{},"readyPort":1}""", "image")]
    [InlineData("""{"kind":"http"}""", "url")]
    [InlineData("""{"kind":"command","command":"x","readyPort":1}""", "service")]
    [InlineData("""{"kind":"tool","tool":"any","environment":{"A":"b"}}""", "environment")]
    [InlineData("""{"kind":"command","command":"x","dependsOn":["end"]}""", "end of the plan")]
    public async Task AStepThatCannotWorkIsRefusedBeforeAnythingRuns(string step, string reason)
    {
        var spec = JsonSerializer.Deserialize<PlanStepSpec>(step, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var docker = new FakeDocker();

        var report = await Execute(CancellationToken.None, docker, spec, new PlanStepSpec { Id = "end", Kind = "tool", Tool = "any", Finally = true });

        Assert.Equal("rejected", report.GetProperty("verdict").GetString());
        Assert.Contains(report.GetProperty("errors").EnumerateArray(), e => e.GetString()!.Contains(reason));
        Assert.Empty(docker.Calls);
    }

    // ── helpers ─────────────────────────────────────────────────────────────
    private static Task<JsonElement> Run(params PlanStepSpec[] steps) => Execute(CancellationToken.None, steps);

    private static Task<JsonElement> Execute(CancellationToken ct, params PlanStepSpec[] steps) => Execute(ct, new FakeDocker(), steps);

    private static async Task<JsonElement> Execute(CancellationToken ct, IPlanToolInvoker tools, params PlanStepSpec[] steps)
    {
        using var workspace = FakeWorkspace.Create(("C.cs", "internal class C { }"));
        var commands = new PlanCommandRunner(new RunCommandService(workspace, new SnitchOptions()));
        var plan = new PlanSpec { Steps = [.. steps], OnFailure = "continue" };
        return ResultAssert.Json(await new PlanExecutionService(commands, tools).RunAsync(plan, ct));
    }

    private static PlanStepSpec Service(string id, string command, string readyText, int? timeoutSeconds = 60) =>
        new() { Id = id, Kind = "service", Command = command, ReadyText = readyText, TimeoutSeconds = timeoutSeconds };

    private static PlanStepSpec Container(string id, string arguments, string readyText) =>
        new() { Id = id, Kind = "container", Arguments = JsonSerializer.Deserialize<JsonElement>(arguments), ReadyText = readyText };

    private static PlanStepSpec Command(string id, string command, string[]? dependsOn = null, string[]? expect = null) =>
        new() { Id = id, Kind = "command", Command = command, DependsOn = dependsOn, Expect = expect };

    private static PlanStepSpec Http(string id, string url, int? status = null, string[]? expect = null) =>
        new() { Id = id, Kind = "http", Url = url, ExpectStatus = status, Expect = expect };

    private static JsonElement Step(JsonElement report, string id) =>
        report.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("id").GetString() == id);

    private static void AssertGone(JsonElement service)
    {
        var pid = service.GetProperty("result").GetProperty("pid").GetInt32();
        Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == pid);
    }

    private sealed class FakeDocker : IPlanToolInvoker
    {
        public List<(string Tool, JsonElement Arguments)> Calls { get; } = [];
        public bool Fails { get; init; }
        public object? Answer { get; init; }
        public IReadOnlyCollection<string> Names => ["any", "docker_run", "docker_logs", "docker_rm"];

        public Task<object?> InvokeAsync(string name, JsonElement? arguments, CancellationToken ct)
        {
            Calls.Add((name, arguments ?? default));
            return Task.FromResult(name switch
            {
                "docker_run" when Fails => new DockerRunResult { Error = "name already in use" },
                "docker_run" => new DockerRunResult { Started = true, ContainerId = "abc123", Container = "db" },
                "docker_logs" => new DockerLogsResult { Logs = "database is ready to accept connections" },
                "docker_rm" => new DockerRemoveResult { Removed = true },
                _ => Answer ?? new { ok = true },
            });
        }
    }

    /// <summary>A tiny site: 200 on /, 404 elsewhere, and it says which host was asked for.</summary>
    private sealed class Site : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public Site()
        {
            _listener.Start();
            _ = ServeAsync();
        }

        public string Url => $"http://localhost:{((IPEndPoint)_listener.LocalEndpoint).Port}/";

        public void Dispose() => _listener.Stop();

        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    using var client = await _listener.AcceptTcpClientAsync();
                    using var reader = new StreamReader(client.GetStream());
                    var request = await reader.ReadLineAsync();
                    if (request is null)
                        continue; // a port check: connected and left

                    var host = "";
                    while (await reader.ReadLineAsync() is { Length: > 0 } header)
                        if (header.StartsWith("Host: ", StringComparison.OrdinalIgnoreCase))
                            host = header[6..].Split(':')[0];

                    var body = Encoding.UTF8.GetBytes($"héllo host={host}");
                    var status = request.StartsWith("GET / ", StringComparison.Ordinal) ? "200 OK" : "404 Not Found";
                    await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
                        $"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    await client.GetStream().WriteAsync(body);
                }
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException or IOException or InvalidOperationException)
            {
                // The test is over.
            }
        }
    }
}
