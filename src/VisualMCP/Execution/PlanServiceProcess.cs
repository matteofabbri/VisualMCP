using System.Collections.Concurrent;
using System.Diagnostics;
using Snitch.Execution;
using Snitch.Platform;

namespace VisualMCP.Execution;

/// <summary>A program a plan keeps running while its other steps use it.</summary>
internal sealed class PlanServiceProcess
{
    private const int KeptLines = 500;

    private readonly Process _process;
    private readonly ProcessJob? _job;
    private readonly ShellScript _script;
    private readonly ConcurrentQueue<string> _lines = new();

    private PlanServiceProcess(Process process, ShellScript script)
    {
        _process = process;
        _script = script;
        process.OutputDataReceived += (_, e) => Keep(e.Data);
        process.ErrorDataReceived += (_, e) => Keep(e.Data);
        process.Start();
        _job = ProcessJob.TryAttach(process);
        try { process.StandardInput.Close(); } catch { /* best-effort */ }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    public int Pid => _process.Id;

    public bool HasExited => _process.HasExited;

    public int? ExitCode => _process.HasExited ? _process.ExitCode : null;

    public string Output => string.Join(Environment.NewLine, _lines);

    public static async Task<PlanServiceProcess> StartAsync(PlanStep step, string defaultDirectory)
    {
        var directory = step.WorkingDirectory ?? defaultDirectory;
        if (!Directory.Exists(directory))
            throw new PlanStepException($"Working directory not found: {directory}");

        var (script, error) = await ShellScript.CreateAsync(step.Command!, step.Shell, "visualmcp").ConfigureAwait(false);
        if (script is null)
            throw new PlanStepException(error!);

        var info = new ProcessStartInfo(script.Executable, script.Arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true, // never the MCP pipe of this server
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetFullPath(directory),
        };
        ProcessRunner.RemoveInheritedMsBuildEnv(info);
        DiskPolicy.ApplyTo(info);
        foreach (var (name, value) in step.Environment)
            info.Environment[name] = value;

        try
        {
            return new PlanServiceProcess(new Process { StartInfo = info }, script);
        }
        catch
        {
            script.Delete();
            throw;
        }
    }

    public async Task StopAsync()
    {
        try { _process.Kill(entireProcessTree: true); } catch { /* already gone */ }
        _job?.Dispose(); // what the tree kill cannot see: children whose parent has already exited
        try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false); } catch { /* best-effort */ }
        _script.Delete();
    }

    private void Keep(string? line)
    {
        if (line is null)
            return;

        _lines.Enqueue(line);
        while (_lines.Count > KeptLines)
            _lines.TryDequeue(out _);
    }
}
