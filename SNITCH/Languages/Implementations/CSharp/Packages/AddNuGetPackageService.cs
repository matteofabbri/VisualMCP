using Snitch.Execution;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Packages;

public interface IAddNuGetPackageService
{
    Task<NuGetResult> RunAsync(string project, string packageId, string? version, bool prerelease, int timeoutSeconds);
}

public sealed class AddNuGetPackageService : IAddNuGetPackageService
{
    private readonly IRoslynWorkspace _workspace;
    public AddNuGetPackageService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<NuGetResult> RunAsync(string project, string packageId, string? version, bool prerelease,
        int timeoutSeconds)
    {
        if (string.IsNullOrWhiteSpace(project))
            return new NuGetFailure { Error = "A project name or .csproj path is required." };
        if (string.IsNullOrWhiteSpace(packageId))
            return new NuGetFailure { Error = "A package id is required." };

        // Resolve the project to a .csproj path: by solution project name, or a direct path.
        string? csproj = null;
        var svc = _workspace;
        var solution = await svc.EnsureSolutionLoadedAsync();
        if (solution is not null)
        {
            var proj = solution.Projects.FirstOrDefault(p => string.Equals(p.Name, project, StringComparison.OrdinalIgnoreCase));
            if (proj?.FilePath is not null) csproj = proj.FilePath;
        }
        if (csproj is null && File.Exists(project)) csproj = Path.GetFullPath(project);
        if (csproj is null)
            return new NuGetFailure
            {
                Error = $"Project '{project}' not found (not a solution project name nor an existing .csproj path).",
            };

        var dir = Path.GetDirectoryName(csproj)!;
        var args = $"add \"{csproj}\" package {packageId}"
            + (string.IsNullOrWhiteSpace(version) ? "" : $" --version {version}")
            + (prerelease ? " --prerelease" : "");

        var (exitCode, timedOut, stdout, stderr, _) = await ProcessRunner.RunAsync("dotnet", args, dir, timeoutSeconds);
        if (timedOut)
            return new NuGetFailure
            {
                Error = $"dotnet add package timed out after {timeoutSeconds}s.",
                Command = $"dotnet {args}",
            };

        var combined = (stdout + "\n" + stderr).Trim();
        if (exitCode != 0)
            return new NuGetFailure
            {
                Error = $"dotnet add package failed (exit {exitCode}).",
                Command = $"dotnet {args}",
                Output = ProcessRunner.Truncate(combined, 3000),
            };

        // Refresh the workspace so later tools see the new reference.
        if (solution is not null && svc.LoadedSolutionPath is { } sln)
            try { await svc.LoadSolutionAsync(sln); } catch { }

        return new NuGetAddResult
        {
            Project = Path.GetFileNameWithoutExtension(csproj),
            Csproj = csproj,
            PackageId = packageId,
            Version = string.IsNullOrWhiteSpace(version) ? "(latest)" : version,
            Prerelease = prerelease,
            Succeeded = true,
            Command = $"dotnet {args}",
            Output = ProcessRunner.Truncate(combined, 3000),
        };
    }
}
