using System.Text.Json;
using Snitch.Execution;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Packages;

/// <summary>Shared helper around `dotnet list package --format json` for the NuGet tools.</summary>
public static class NuGetCli
{
    public sealed record Package(
        string Project, string Framework, string Id,
        string? Requested, string? Resolved, string? Latest,
        bool Transitive, List<NuGetVulnerability> Vulnerabilities, List<string> DeprecationReasons);

    public static async Task<(string? target, NuGetFailure? error)> ResolveTargetAsync(
        IRoslynWorkspace workspace, string? projectName)
    {
        var solution = await workspace.EnsureSolutionLoadedAsync();

        if (projectName is not null)
        {
            if (solution is null) return (null, NoSolution());
            var proj = solution.Projects.FirstOrDefault(p =>
                string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
            if (proj is null)
                return (null, new NuGetFailure { Error = $"Project '{projectName}' not found in the solution." });
            if (proj.FilePath is null)
                return (null, new NuGetFailure { Error = $"Project '{projectName}' has no file path on disk." });
            return (proj.FilePath, null);
        }

        var sln = workspace.LoadedSolutionPath ?? solution?.FilePath;
        if (sln is null) return (null, NoSolution());
        return (sln, null);
    }

    public static NuGetFailure NoSolution() => new()
    {
        Error = "No C# solution could be auto-located from the working directory. Call load_solution with an explicit path to the .sln/.slnx.",
    };

    public static async Task<(List<Package>? packages, NuGetFailure? error)> ListAsync(
        string target, string extraFlags, int timeoutSeconds)
    {
        var args = $"list \"{target}\" package {extraFlags} --format json".Replace("  ", " ").Trim();
        var dir  = Directory.Exists(target) ? target : (Path.GetDirectoryName(target) ?? Directory.GetCurrentDirectory());

        var (exitCode, timedOut, stdout, stderr, _) = await ProcessRunner.RunAsync("dotnet", args, dir, timeoutSeconds);

        if (timedOut)
            return (null, new NuGetFailure
            {
                Error = $"'dotnet list package' timed out after {timeoutSeconds}s (slow NuGet feed?). Command: dotnet {args}",
                Command = $"dotnet {args}",
            });

        var jsonStart = stdout.IndexOf('{');
        if (jsonStart < 0)
            return (null, new NuGetFailure
            {
                Error = "dotnet returned no JSON. The project may need restoring first — run build_project (or 'dotnet restore').",
                ExitCode = exitCode,
                Output = ProcessRunner.Truncate(string.IsNullOrWhiteSpace(stderr) ? stdout : stdout + "\n" + stderr, 2000),
                Command = $"dotnet {args}",
            });

        try { return (Parse(stdout[jsonStart..]), null); }
        catch (Exception ex)
        {
            return (null, new NuGetFailure
            {
                Error = $"Failed to parse dotnet output: {ex.Message}",
                Output = ProcessRunner.Truncate(stdout, 2000),
                Command = $"dotnet {args}",
            });
        }
    }

    private static List<Package> Parse(string json)
    {
        var list = new List<Package>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("projects", out var projects)) return list;

        foreach (var proj in projects.EnumerateArray())
        {
            var projPath = proj.TryGetProperty("path", out var pp) ? pp.GetString() ?? "" : "";
            var projName = Path.GetFileNameWithoutExtension(projPath);

            if (!proj.TryGetProperty("frameworks", out var fws)) continue;

            foreach (var fw in fws.EnumerateArray())
            {
                var fwName = fw.TryGetProperty("framework", out var fn) ? fn.GetString() ?? "" : "";
                Collect(fw, "topLevelPackages", transitive: false);
                Collect(fw, "transitivePackages", transitive: true);

                void Collect(JsonElement frameworkEl, string property, bool transitive)
                {
                    if (!frameworkEl.TryGetProperty(property, out var arr) || arr.ValueKind != JsonValueKind.Array) return;

                    foreach (var p in arr.EnumerateArray())
                    {
                        string? S(string n) => p.TryGetProperty(n, out var v) ? v.GetString() : null;

                        var vulns = new List<NuGetVulnerability>();
                        if (p.TryGetProperty("vulnerabilities", out var va) && va.ValueKind == JsonValueKind.Array)
                            foreach (var v in va.EnumerateArray())
                                vulns.Add(new NuGetVulnerability(
                                    v.TryGetProperty("severity", out var sv) ? sv.GetString() : null,
                                    v.TryGetProperty("advisoryurl", out var au) ? au.GetString() : null));

                        var deps = new List<string>();
                        if (p.TryGetProperty("deprecationReasons", out var da) && da.ValueKind == JsonValueKind.Array)
                            foreach (var d in da.EnumerateArray())
                                if (d.GetString() is { } s) deps.Add(s);

                        list.Add(new Package(projName, fwName, S("id") ?? "?",
                            S("requestedVersion"), S("resolvedVersion"), S("latestVersion"),
                            transitive, vulns, deps));
                    }
                }
            }
        }

        return list;
    }
}
