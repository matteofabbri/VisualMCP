using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Languages.CSharp.Packages;

namespace VisualMCP.Tools.CSharp.Packages;

[McpServerToolType]
public static class InspectPackageTool
{
    [McpServerTool(Name = "inspect_package"), Description(
        "One-shot: locate a NuGet package's assembly in the local cache AND inspect its public API (types, " +
        "members, signatures). Combines locate_nuget_package + inspect_assembly so you pass a package id + " +
        "version instead of finding the .dll path yourself. Picks the best lib target framework automatically. " +
        "dependencies=true also resolves the direct dependencies the package's .nuspec declares and returns each " +
        "one's API (types only), so 'which package pulls in that type?' is one call instead of a locate/inspect " +
        "chain. For SEVERAL packages in one call use inspect_packages (it replaces calling this once per package). " +
        "Read-only.")]
    public static object InspectPackage(
        IPackageInspectionService pkg,
        [Description("The package id, e.g. 'Newtonsoft.Json'.")] string packageId,
        [Description("Optional: version (e.g. '13.0.3'). Omit for the highest cached version.")] string? version = null,
        [Description("Optional: target framework folder to pick (e.g. 'net8.0'). Omit to auto-pick the best.")] string? targetFramework = null,
        [Description("Optional: only include types whose full name contains this substring (case-insensitive).")] string? typeFilter = null,
        [Description("Include each type's members (default: true).")] bool includeMembers = true,
        [Description("Maximum number of types to return (default: 300).")] int maxTypes = 300,
        [Description("Also resolve the package's direct .nuspec dependencies and list their APIs (types only, up to 80 types each). Default: false.")] bool dependencies = false)
        => pkg.InspectPackage(packageId, version, targetFramework, typeFilter, includeMembers, maxTypes, dependencies);
}
