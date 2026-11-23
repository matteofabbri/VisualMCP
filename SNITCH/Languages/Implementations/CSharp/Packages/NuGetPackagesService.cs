using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Packages;

/// <summary>Reads installed NuGet packages, available updates, vulnerabilities, and locates cached package DLLs.</summary>
public interface INuGetPackagesService
{
    Task<NuGetResult> ListAsync(string? projectName, bool includeTransitive, int timeoutSeconds);
    Task<NuGetResult> CheckUpdatesAsync(string? projectName, bool includePrerelease, bool includeTransitive, int timeoutSeconds);
    Task<NuGetResult> CheckVulnerabilitiesAsync(string? projectName, bool includeTransitive, int timeoutSeconds);
    NuGetResult Locate(string packageId, string? version);
}

public sealed class NuGetPackagesService : INuGetPackagesService
{
    private readonly IRoslynWorkspace _workspace;
    public NuGetPackagesService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<NuGetResult> ListAsync(string? projectName, bool includeTransitive, int timeoutSeconds)
    {
        var (target, targetErr) = await NuGetCli.ResolveTargetAsync(_workspace, projectName);
        if (targetErr is not null) return targetErr;

        var (packages, error) = await NuGetCli.ListAsync(
            target!, includeTransitive ? "--include-transitive" : "", timeoutSeconds);
        if (error is not null) return error;

        var conflicts = packages!
            .Where(p => !p.Transitive && p.Resolved is not null)
            .GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(x => x.Resolved).Distinct().Count() > 1)
            .Select(g => new NuGetConflict(
                g.Key,
                g.GroupBy(x => x.Resolved)
                    .Select(vg => new NuGetVersionGroup(
                        vg.Key,
                        vg.Select(x => x.Project).Distinct().ToList()))
                    .ToList()))
            .ToList();

        return new NuGetListResult
        {
            Target = Path.GetFileName(target),
            ProjectFilter = projectName ?? "all",
            PackageCount = packages!.Count,
            ConflictCount = conflicts.Count,
            Conflicts = conflicts,
            Packages = packages.Select(p => new NuGetPackageRow(
                p.Project, p.Framework, p.Id, p.Requested, p.Resolved, p.Transitive)).ToList(),
        };
    }

    public async Task<NuGetResult> CheckUpdatesAsync(string? projectName, bool includePrerelease,
        bool includeTransitive, int timeoutSeconds)
    {
        var (target, targetErr) = await NuGetCli.ResolveTargetAsync(_workspace, projectName);
        if (targetErr is not null) return targetErr;

        var flags = "--outdated"
            + (includePrerelease ? " --include-prerelease" : "")
            + (includeTransitive ? " --include-transitive" : "");

        var (packages, error) = await NuGetCli.ListAsync(target!, flags, timeoutSeconds);
        if (error is not null) return error;

        var updates = packages!
            .Where(p => p.Latest is not null && p.Latest != p.Resolved)
            .Select(p => new NuGetUpdateRow(p.Id, p.Project, p.Framework, p.Resolved, p.Latest, p.Transitive))
            .OrderBy(u => u.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new NuGetUpdatesResult
        {
            Target = Path.GetFileName(target),
            ProjectFilter = projectName ?? "all",
            IncludePrerelease = includePrerelease,
            OutdatedCount = updates.Count,
            Updates = updates,
            Note = updates.Count == 0 ? "All packages are up to date (for the selected scope)." : null,
        };
    }

    public async Task<NuGetResult> CheckVulnerabilitiesAsync(string? projectName, bool includeTransitive,
        int timeoutSeconds)
    {
        var (target, targetErr) = await NuGetCli.ResolveTargetAsync(_workspace, projectName);
        if (targetErr is not null) return targetErr;

        var flags = "--vulnerable" + (includeTransitive ? " --include-transitive" : "");

        var (packages, error) = await NuGetCli.ListAsync(target!, flags, timeoutSeconds);
        if (error is not null) return error;

        var vulnerable = packages!
            .Where(p => p.Vulnerabilities.Count > 0)
            .Select(p => new NuGetVulnerableRow(
                p.Id, p.Project, p.Framework, p.Resolved, p.Transitive, p.Vulnerabilities))
            .ToList();

        var bySeverity = vulnerable
            .SelectMany(v => v.Vulnerabilities)
            .GroupBy(v => v.Severity ?? "unknown")
            .ToDictionary(g => g.Key, g => g.Count());

        return new NuGetVulnerabilitiesResult
        {
            Target = Path.GetFileName(target),
            ProjectFilter = projectName ?? "all",
            IncludeTransitive = includeTransitive,
            VulnerablePackageCount = vulnerable.Count,
            AdvisoryCount = vulnerable.Sum(v => v.Vulnerabilities.Count),
            BySeverity = bySeverity,
            Vulnerabilities = vulnerable,
            Note = vulnerable.Count == 0 ? "No known vulnerabilities found (for the selected scope)." : null,
        };
    }

    public NuGetResult Locate(string packageId, string? version)
    {
        if (string.IsNullOrWhiteSpace(packageId))
            return new NuGetFailure { Error = "A package id is required." };

        var nugetRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

        var pkgDir = Path.Combine(nugetRoot, packageId.Trim().ToLowerInvariant());
        if (!Directory.Exists(pkgDir))
            return new NuGetLocateResult
            {
                PackageId = packageId,
                NugetRoot = nugetRoot,
                Found = false,
                Message = $"Package '{packageId}' is not in the NuGet cache.",
            };

        var cachedVersions = Directory.EnumerateDirectories(pkgDir)
            .Select(Path.GetFileName).Where(n => n is not null).Select(n => n!)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        if (string.IsNullOrWhiteSpace(version))
            return new NuGetLocateResult
            {
                PackageId = packageId,
                CacheDir = pkgDir,
                Found = true,
                VersionCount = cachedVersions.Count,
                Versions = cachedVersions,
                Note = "Pass a version to list its assemblies.",
            };

        var versionDir = Path.Combine(pkgDir, version.Trim());
        if (!Directory.Exists(versionDir))
            return new NuGetLocateResult
            {
                PackageId = packageId,
                RequestedVersion = version,
                Found = false,
                Message = $"Version '{version}' is not cached.",
                AvailableVersions = cachedVersions,
            };

        var libFrameworks = new List<NuGetLibFramework>();
        var libDir = Path.Combine(versionDir, "lib");
        if (Directory.Exists(libDir))
            foreach (var tfmDir in Directory.EnumerateDirectories(libDir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                var dlls = SafeDlls(tfmDir).Select(Path.GetFileName)
                    .Where(n => n is not null).Select(n => n!).ToList();
                if (dlls.Count > 0)
                    libFrameworks.Add(new NuGetLibFramework(Path.GetFileName(tfmDir), dlls));
            }

        var allDlls = SafeDlls(versionDir, recursive: true)
            .Select(f => Path.GetRelativePath(versionDir, f))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

        return new NuGetLocateResult
        {
            PackageId = packageId,
            Version = version,
            Found = true,
            Path = versionDir,
            LibFrameworkCount = libFrameworks.Count,
            LibFrameworks = libFrameworks,
            DllCount = allDlls.Count,
            Dlls = allDlls,
        };
    }

    private static IEnumerable<string> SafeDlls(string dir, bool recursive = false)
    {
        try { return Directory.EnumerateFiles(dir, "*.dll", new EnumerationOptions { RecurseSubdirectories = recursive, IgnoreInaccessible = true }); }
        catch { return Array.Empty<string>(); }
    }
}
