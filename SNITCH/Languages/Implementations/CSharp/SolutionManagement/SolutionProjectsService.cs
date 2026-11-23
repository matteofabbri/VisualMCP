using Snitch.Execution;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.SolutionManagement;

/// <summary>Adds/removes projects to/from a solution via the dotnet CLI.</summary>
public interface ISolutionProjectsService
{
    Task<SolutionProjectsResult> AddAsync(string[] projectPaths, string? solutionPath, int timeoutSeconds);
    Task<SolutionProjectsResult> RemoveAsync(string[] projectPaths, string? solutionPath, int timeoutSeconds);
}

public sealed class SolutionProjectsService : ISolutionProjectsService
{
    private readonly IRoslynWorkspace _workspace;
    public SolutionProjectsService(IRoslynWorkspace workspace) => _workspace = workspace;

    private async Task<(string? sln, SolutionProjectsResult? error)> ResolveSlnAsync(string? solutionPath)
    {
        if (!string.IsNullOrWhiteSpace(solutionPath))
        {
            if (!File.Exists(solutionPath))
                return (null, new SolutionProjectsResult { Error = $"Solution file not found: {solutionPath}" });
            return (Path.GetFullPath(solutionPath), null);
        }

        var svc = _workspace;
        await svc.EnsureSolutionLoadedAsync();
        var sln = svc.LoadedSolutionPath;
        if (sln is null)
            return (null, new SolutionProjectsResult
            {
                Error = "No solution loaded or auto-located. Pass solutionPath, or open a .sln/.slnx first.",
            });
        return (sln, null);
    }

    private async Task<List<string>> ListProjectsAsync(string sln)
    {
        var dir = Path.GetDirectoryName(sln)!;
        var (_, _, stdout, _, _) = await ProcessRunner.RunAsync("dotnet", $"sln \"{sln}\" list", dir, 30);
        return stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r').Trim())
            .Where(l => l.Length > 0
                        && !l.StartsWith("Project", StringComparison.OrdinalIgnoreCase)
                        && !l.StartsWith("---", StringComparison.Ordinal))
            .ToList();
    }

    private async Task ReloadAsync(string sln)
    {
        try { await _workspace.LoadSolutionAsync(sln); } catch { /* best-effort */ }
    }

    public async Task<SolutionProjectsResult> AddAsync(string[] projectPaths, string? solutionPath, int timeoutSeconds)
    {
        if (projectPaths is null || projectPaths.Length == 0)
            return new SolutionProjectsResult { Error = "Provide at least one .csproj path to add." };

        var (sln, error) = await ResolveSlnAsync(solutionPath);
        if (error is not null) return error;

        var missing = projectPaths.Where(p => !File.Exists(p)).ToList();
        if (missing.Count > 0)
            return new SolutionProjectsResult { Error = $"Project file(s) not found: {string.Join(", ", missing)}" };

        var dir = Path.GetDirectoryName(sln!)!;
        var args = $"sln \"{sln}\" add " + string.Join(" ", projectPaths.Select(p => $"\"{p}\""));

        var (exitCode, timedOut, stdout, stderr, _) = await ProcessRunner.RunAsync("dotnet", args, dir, timeoutSeconds);
        if (timedOut) return new SolutionProjectsResult { Error = "dotnet sln add timed out." };
        if (exitCode != 0)
            return new SolutionProjectsResult
            {
                Error = $"dotnet sln add failed: {stderr.Trim()}",
                Output = ProcessRunner.Truncate(stdout, 2000),
                Command = $"dotnet {args}",
            };

        await ReloadAsync(sln!);
        var projects = await ListProjectsAsync(sln!);

        return new SolutionProjectsResult
        {
            Solution = Path.GetFileName(sln),
            Added = projectPaths.ToList(),
            ProjectCount = projects.Count,
            Projects = projects,
            Output = ProcessRunner.Truncate(stdout.Trim(), 2000),
        };
    }

    public async Task<SolutionProjectsResult> RemoveAsync(string[] projectPaths, string? solutionPath, int timeoutSeconds)
    {
        if (projectPaths is null || projectPaths.Length == 0)
            return new SolutionProjectsResult { Error = "Provide at least one .csproj path to remove." };

        var (sln, error) = await ResolveSlnAsync(solutionPath);
        if (error is not null) return error;

        var dir = Path.GetDirectoryName(sln!)!;
        var args = $"sln \"{sln}\" remove " + string.Join(" ", projectPaths.Select(p => $"\"{p}\""));

        var (exitCode, timedOut, stdout, stderr, _) = await ProcessRunner.RunAsync("dotnet", args, dir, timeoutSeconds);
        if (timedOut) return new SolutionProjectsResult { Error = "dotnet sln remove timed out." };
        if (exitCode != 0)
            return new SolutionProjectsResult
            {
                Error = $"dotnet sln remove failed: {stderr.Trim()}",
                Output = ProcessRunner.Truncate(stdout, 2000),
                Command = $"dotnet {args}",
            };

        await ReloadAsync(sln!);
        var projects = await ListProjectsAsync(sln!);

        return new SolutionProjectsResult
        {
            Solution = Path.GetFileName(sln),
            Removed = projectPaths.ToList(),
            ProjectCount = projects.Count,
            Projects = projects,
            Output = ProcessRunner.Truncate(stdout.Trim(), 2000),
        };
    }
}
