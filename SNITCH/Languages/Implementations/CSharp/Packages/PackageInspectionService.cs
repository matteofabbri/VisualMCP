using System.Xml.Linq;
using Snitch.Languages.CSharp.Reflection;

namespace Snitch.Languages.CSharp.Packages;

/// <summary>
/// Chains "locate the package DLL in the NuGet cache" with "inspect its public API", so a
/// caller passes a package id + version instead of finding the .dll path itself. With
/// <c>dependencies: true</c> it also resolves the direct dependencies declared by the package's
/// .nuspec and lists their APIs — the answer a locate_nuget_package → inspect_assembly pair
/// used to take two calls to get.
/// </summary>
/// <remarks>
/// Decompilation is not part of this server: the <c>visualmcp</c> skill hands binary and
/// .NET decompilation to REA. Inspection reads metadata only, which is why it stays.
/// </remarks>
public interface IPackageInspectionService
{
    object InspectPackage(string packageId, string? version, string? targetFramework, string? typeFilter, bool includeMembers, int maxTypes, bool dependencies = false);
}

public sealed class PackageInspectionService : IPackageInspectionService
{
    /// <summary>Dependency APIs are listed as type names only, capped lower than the main package.</summary>
    private const int DependencyTypeCap = 80;

    private readonly IInspectAssemblyService _inspect;

    public PackageInspectionService(IInspectAssemblyService inspect)
    {
        _inspect = inspect;
    }

    public object InspectPackage(string packageId, string? version, string? targetFramework, string? typeFilter, bool includeMembers, int maxTypes, bool dependencies = false)
    {
        var resolved = Resolve(packageId, version, targetFramework);
        if (resolved.Error is not null) return new { error = resolved.Error };

        var primary = _inspect.Run(resolved.Dll!, typeFilter, includeMembers, maxTypes);
        if (!dependencies) return primary;

        var rows = new List<object>();
        foreach (var dependency in ReadDependencies(resolved.PackageDir!, resolved.Version!, resolved.Tfm!))
        {
            var dep = Resolve(dependency.Id, null, null);
            if (dep.Error is not null)
            {
                rows.Add(new { id = dependency.Id, requested = dependency.VersionRange, error = dep.Error });
                continue;
            }

            rows.Add(new
            {
                id = dependency.Id,
                requested = dependency.VersionRange,
                version = dep.Version,
                targetFramework = dep.Tfm,
                api = _inspect.Run(dep.Dll!, typeFilter, includeMembers: false, maxTypes: Math.Min(maxTypes, DependencyTypeCap)),
            });
        }

        return new
        {
            packageId,
            version = resolved.Version,
            targetFramework = resolved.Tfm,
            api = primary,
            dependencies = rows,
        };
    }

    /// <summary>
    /// The direct dependencies a package's .nuspec declares, for the chosen target framework when
    /// the nuspec has dependency groups (every group, distinct by id, when none names that framework).
    /// </summary>
    public static IReadOnlyList<PackageDependency> ReadDependencies(string packageDir, string version, string targetFramework)
    {
        var versionDir = Path.Combine(packageDir, version);
        string? nuspec;
        try
        {
            nuspec = Directory.Exists(versionDir)
                ? Directory.EnumerateFiles(versionDir, "*.nuspec").FirstOrDefault()
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        if (nuspec is null) return [];

        XDocument document;
        try { document = XDocument.Load(nuspec); }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return [];
        }

        // Match on local names: a real .nuspec carries a default xml namespace, and XName equality
        // would never find "dependencies" without it.
        var dependencies = document.Descendants().FirstOrDefault(e => e.Name.LocalName == "dependencies");
        if (dependencies is null) return [];

        var groups = dependencies.Elements().Where(e => e.Name.LocalName == "group").ToList();
        IEnumerable<XElement> entries;
        if (groups.Count == 0)
        {
            entries = dependencies.Elements().Where(e => e.Name.LocalName == "dependency");
        }
        else
        {
            var match = groups.FirstOrDefault(g =>
                string.Equals(
                    NormalizeFramework(g.Attribute("targetFramework")?.Value),
                    NormalizeFramework(targetFramework),
                    StringComparison.OrdinalIgnoreCase));
            entries = match is not null
                ? match.Elements().Where(e => e.Name.LocalName == "dependency")
                : groups.SelectMany(g => g.Elements().Where(e => e.Name.LocalName == "dependency"));
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<PackageDependency>();
        foreach (var entry in entries)
        {
            string? id = entry.Attribute("id")?.Value?.Trim();
            if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
            result.Add(new PackageDependency(id, entry.Attribute("version")?.Value?.Trim()));
        }

        return result;
    }

    private static string NormalizeFramework(string? framework) =>
        string.IsNullOrWhiteSpace(framework)
            ? string.Empty
            : framework.Trim().TrimStart('.').Replace(" ", string.Empty).ToLowerInvariant();

    /// <summary>Locate a package's primary lib assembly in the NuGet cache.</summary>
    private static (string? Dll, string? Version, string? Tfm, string? PackageDir, string? Error) Resolve(string packageId, string? version, string? targetFramework)
    {
        if (string.IsNullOrWhiteSpace(packageId))
            return (null, null, null, null, "A package id is required.");

        var nugetRoot = Environment.GetEnvironmentVariable("NUGET_PACKAGES")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

        var pkgDir = Path.Combine(nugetRoot, packageId.Trim().ToLowerInvariant());
        if (!Directory.Exists(pkgDir))
            return (null, null, null, null, $"Package '{packageId}' is not in the NuGet cache. Add or restore the package first.");

        var versions = Directory.EnumerateDirectories(pkgDir).Select(Path.GetFileName).Where(n => n is not null).ToList()!;
        if (versions.Count == 0)
            return (null, null, null, null, $"No cached versions for '{packageId}'.");

        string chosenVersion;
        if (!string.IsNullOrWhiteSpace(version))
        {
            chosenVersion = version.Trim();
            if (!versions.Contains(chosenVersion, StringComparer.OrdinalIgnoreCase))
                return (null, null, null, null, $"Version '{version}' not cached. Available: {string.Join(", ", versions)}");
        }
        else
        {
            // Pick the highest cached version (best-effort numeric sort).
            chosenVersion = versions.OrderBy(v => System.Version.TryParse(v.Split('-')[0], out var pv) ? pv : new System.Version(0, 0), Comparer<System.Version>.Default)
                                    .ThenBy(v => v, StringComparer.OrdinalIgnoreCase)
                                    .Last();
        }

        var libDir = Path.Combine(pkgDir, chosenVersion, "lib");
        if (!Directory.Exists(libDir))
            return (null, chosenVersion, null, null, $"Package '{packageId}' {chosenVersion} has no 'lib' folder (it may be metadata/analyzer-only).");

        var tfmDirs = Directory.EnumerateDirectories(libDir).Select(Path.GetFileName).Where(n => n is not null).ToList()!;
        if (tfmDirs.Count == 0)
            return (null, chosenVersion, null, null, $"No target-framework folders under lib for '{packageId}' {chosenVersion}.");

        string chosenTfm;
        if (!string.IsNullOrWhiteSpace(targetFramework) && tfmDirs.Contains(targetFramework, StringComparer.OrdinalIgnoreCase))
            chosenTfm = tfmDirs.First(t => t.Equals(targetFramework, StringComparison.OrdinalIgnoreCase));
        else
            chosenTfm = PickBestTfm(tfmDirs);

        var tfmPath = Path.Combine(libDir, chosenTfm);
        var dlls = Directory.GetFiles(tfmPath, "*.dll");
        if (dlls.Length == 0)
            return (null, chosenVersion, chosenTfm, null, $"No .dll under lib/{chosenTfm} for '{packageId}' {chosenVersion}.");

        // Prefer the assembly matching the package id, else the first.
        var dll = dlls.FirstOrDefault(d => Path.GetFileNameWithoutExtension(d).Equals(packageId, StringComparison.OrdinalIgnoreCase)) ?? dlls[0];
        return (dll, chosenVersion, chosenTfm, Path.Combine(pkgDir, chosenVersion), null);
    }

    private static string PickBestTfm(List<string> tfms)
    {
        // Prefer modern net (net8.0/net9.0/net10.0…) > netstandard > netcoreapp > netN (framework).
        int Score(string t)
        {
            var l = t.ToLowerInvariant();
            if (l.StartsWith("net") && l.Length > 3 && char.IsDigit(l[3]) && l.Contains('.')) return 400; // net5.0+
            if (l.StartsWith("netstandard")) return 300;
            if (l.StartsWith("netcoreapp")) return 200;
            if (l.StartsWith("net")) return 100; // net48 etc.
            return 0;
        }
        return tfms.OrderByDescending(Score).ThenByDescending(t => t, StringComparer.OrdinalIgnoreCase).First();
    }
}
