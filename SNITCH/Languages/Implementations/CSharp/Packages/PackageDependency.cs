namespace Snitch.Languages.CSharp.Packages;

/// <summary>
/// One direct dependency a NuGet package's .nuspec declares: the package id and the version range
/// as written (<c>[13.0.3, )</c>). The range is reported, not enforced — the cached version is used.
/// </summary>
/// <param name="Id">The dependency package id.</param>
/// <param name="VersionRange">The version range as the .nuspec declares it, or null when absent.</param>
public sealed record PackageDependency(string Id, string? VersionRange);
