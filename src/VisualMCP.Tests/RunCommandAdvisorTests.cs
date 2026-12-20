using VisualMCP.Execution;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The note run_command adds when a script should have been one run_plan call: polling with a sleep,
/// a background job, or several independent heavy commands chained together.
/// </summary>
public sealed class RunCommandAdvisorTests
{
    [Theory]
    [InlineData("dotnet build -c Release")]
    [InlineData("Get-Content build.log | Select-String ' error '")]
    [InlineData("Get-ChildItem -Recurse *.csproj | ForEach-Object { $_.Name }")]
    [InlineData("")]
    public void ASingleCommandGetsNoAdvice(string command)
        => Assert.Null(RunCommandAdvisor.Advise(command));

    [Fact]
    public void PollingWithASleepPointsToRunPlan()
    {
        var advice = RunCommandAdvisor.Advise("Start-Sleep -Seconds 170; Get-ChildItem .visualMCP\\c-*.txt");

        Assert.NotNull(advice);
        Assert.Contains("run_plan", advice);
        Assert.Contains("sleep", advice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ABackgroundJobPointsToRunPlan()
    {
        var advice = RunCommandAdvisor.Advise("Start-Job -ScriptBlock { dotnet test }");

        Assert.NotNull(advice);
        Assert.Contains("background", advice);
    }

    [Fact]
    public void ChainedIndependentCommandsAreCountedAndMappedToTools()
    {
        var advice = RunCommandAdvisor.Advise(
            "dotnet build -c Release\ndotnet test -f net9.0 --no-build\ngit diff --name-only 9d10a5a HEAD");

        Assert.NotNull(advice);
        Assert.Contains("3 independent commands", advice);
        Assert.Contains("build_project", advice);
        Assert.Contains("run_tests", advice);
        Assert.Contains("git_diff", advice);
    }

    [Fact]
    public void TheSameCommandTwiceIsNotAChain()
        => Assert.DoesNotContain("run_plan", RunCommandAdvisor.Advise("git diff a b; git diff c d"));

    [Fact]
    public void BashSleepIsRecognisedButAWordContainingSleepIsNot()
    {
        Assert.NotNull(RunCommandAdvisor.Advise("make & sleep 30; cat out.log"));
        Assert.Null(RunCommandAdvisor.Advise("echo nosleep10"));
    }

    [Theory]
    [InlineData("Remove-Item .visualMCP\\t13-*.txt; Start-Process powershell -ArgumentList '-File run.ps1'")]
    [InlineData("Start-Process dotnet -ArgumentList 'test' -NoNewWindow")]
    public void StartProcessWithoutWaitIsABackgroundJob(string command)
        => Assert.Contains("background", RunCommandAdvisor.Advise(command));

    [Fact]
    public void StartProcessThatWaitsIsNot()
        => Assert.Null(RunCommandAdvisor.Advise("Start-Process msiexec -ArgumentList '/i x.msi' -Wait"));

    [Fact]
    public void ConsecutiveCallsBecomeAStreak()
    {
        var history = new RunCommandHistory(TimeSpan.FromMinutes(2));
        var t = DateTimeOffset.UnixEpoch;

        Assert.Null(history.Record("dotnet build ClickHouse.Driver.sln", t, t.AddSeconds(20)));
        var note = history.Record("dotnet build ClickHouse.Driver.Tcp.Tests", t.AddSeconds(60), t.AddSeconds(80));

        Assert.NotNull(note);
        Assert.Contains("#2", note);
        Assert.Contains("ClickHouse.Driver.sln", note);
        Assert.Contains("run_plan", note);
    }

    [Fact]
    public void ALongPauseEndsTheStreak()
    {
        var history = new RunCommandHistory(TimeSpan.FromMinutes(2));
        var t = DateTimeOffset.UnixEpoch;

        history.Record("dotnet build", t, t.AddSeconds(10));
        Assert.Null(history.Record("dotnet test", t.AddMinutes(10), t.AddMinutes(11)));
    }

    [Fact]
    public void ALoneGitCommandNamesItsTool()
    {
        var advice = RunCommandAdvisor.Advise("git status --short");

        Assert.NotNull(advice);
        Assert.Contains("git_status", advice);
        Assert.DoesNotContain("run_plan", advice);
    }

    [Fact]
    public void AddAmendAndPushNameEveryTool()
    {
        var advice = RunCommandAdvisor.Advise(
            "git status --short; git add -u; git commit --amend --no-edit -q; git push origin HEAD --force-with-lease");

        Assert.NotNull(advice);
        Assert.Contains("run_plan", advice);
        foreach (var tool in new[] { "git_status", "git_stage", "git_amend", "git_sync" })
            Assert.Contains(tool, advice);
        Assert.DoesNotContain("git_commit,", advice);
    }

    [Theory]
    [InlineData("Start-Sleep 150; Get-ChildItem .visualMCP\\t13-tcp*")]
    [InlineData("Start-Sleep -Seconds 168; Get-Content out.log")]
    [InlineData("  sleep 90 && cat out.log")]
    public void ALongLeadingSleepIsRefused(string command)
        => Assert.Contains("Refused without running", RunCommandAdvisor.RefuseLeadingSleep(command));

    [Theory]
    [InlineData("Start-Sleep 5; curl http://localhost:5000/health")]
    [InlineData("dotnet build; Start-Sleep 150")]
    [InlineData("git status")]
    public void AShortOrNonLeadingSleepIsNotRefused(string command)
        => Assert.Null(RunCommandAdvisor.RefuseLeadingSleep(command));
}
