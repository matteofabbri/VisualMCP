using System.Runtime.InteropServices;
using System.Text.Json;

namespace Snitch.Execution;

/// <summary>Reports the local toolchain: .NET SDKs/runtimes, Visual Studio, MSVC, OS and given paths.</summary>
public interface IEnvironmentInfoService
{
    Task<EnvironmentInfoResult> RunAsync(string[]? paths);
}

public sealed class EnvironmentInfoService : IEnvironmentInfoService
{
    public async Task<EnvironmentInfoResult> RunAsync(string[]? paths)
    {
        var workDir = Directory.GetCurrentDirectory();

        async Task<string> Capture(string exe, string args)
        {
            try
            {
                var (_, _, stdout, stderr, _) = await ProcessRunner.RunAsync(exe, args, workDir, 30);
                var text = (stdout + stderr).Trim();
                return text.Length == 0 ? "(no output)" : text;
            }
            catch (Exception ex) { return $"(failed: {ex.Message})"; }
        }

        static string[] Lines(string s) =>
            s.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

        var dotnetVersion  = await Capture("dotnet", "--version");
        var dotnetSdks     = Lines(await Capture("dotnet", "--list-sdks"));
        var dotnetRuntimes = Lines(await Capture("dotnet", "--list-runtimes"));

        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var vswhere = Path.Combine(pf86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
        object vsInfo;
        var vsInstallPaths = new List<string>();
        if (File.Exists(vswhere))
        {
            var json = await Capture(vswhere, "-all -prerelease -products * -format json -utf8");
            try
            {
                using var doc = JsonDocument.Parse(json);
                var installs = doc.RootElement.EnumerateArray().Select(e =>
                {
                    var path = e.TryGetProperty("installationPath", out var p) ? p.GetString() : null;
                    if (path is not null) vsInstallPaths.Add(path);
                    return new VisualStudioInstall(
                        e.TryGetProperty("displayName", out var d) ? d.GetString() : null,
                        e.TryGetProperty("installationVersion", out var v) ? v.GetString() : null,
                        path);
                }).ToList();
                vsInfo = new VisualStudioInfo(vswhere, installs.Count, installs, null, null, null);
            }
            catch
            {
                vsInfo = new VisualStudioInfo(vswhere, null, null, null, true, ProcessRunner.Truncate(json, 2000));
            }
        }
        else
        {
            vsInfo = new VisualStudioInfo(null, null, null,
                "vswhere.exe not found; no Visual Studio installer present.", null, null);
        }

        var clOnPath = FindOnPath("cl.exe");
        var clInVs = new List<string>();
        foreach (var vsPath in vsInstallPaths)
        {
            var msvcRoot = Path.Combine(vsPath, "VC", "Tools", "MSVC");
            if (!Directory.Exists(msvcRoot)) continue;
            foreach (var verDir in SafeDirs(msvcRoot))
                foreach (var rel in new[] { @"bin\Hostx64\x64\cl.exe", @"bin\Hostx86\x86\cl.exe" })
                {
                    var cl = Path.Combine(verDir, rel);
                    if (File.Exists(cl)) clInVs.Add(cl);
                }
        }

        List<EnvironmentPathInfo>? pathInfos = null;
        if (paths is { Length: > 0 })
        {
            pathInfos = new List<EnvironmentPathInfo>();
            foreach (var raw in paths)
            {
                var path = raw?.Trim();
                if (string.IsNullOrEmpty(path)) continue;
                try
                {
                    if (File.Exists(path))
                    {
                        var fi = new FileInfo(path);
                        pathInfos.Add(new EnvironmentPathInfo(
                            path, true, "file", fi.Length, Math.Round(fi.Length / 1024d / 1024d, 2),
                            fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"), null));
                    }
                    else if (Directory.Exists(path))
                    {
                        var di = new DirectoryInfo(path);
                        pathInfos.Add(new EnvironmentPathInfo(
                            path, true, "directory", null, null,
                            di.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"), null));
                    }
                    else pathInfos.Add(new EnvironmentPathInfo(path, false, null, null, null, null, null));
                }
                catch (Exception ex)
                {
                    pathInfos.Add(new EnvironmentPathInfo(path, null, null, null, null, null, ex.Message));
                }
            }
        }

        return new EnvironmentInfoResult
        {
            Os = RuntimeInformation.OSDescription,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            WorkingDirectory = workDir,
            Dotnet = new DotnetToolchain(dotnetVersion, dotnetSdks, dotnetRuntimes),
            VisualStudio = (VisualStudioInfo)vsInfo,
            Msvc = new MsvcToolchain(
                clOnPath,
                clInVs,
                clOnPath is null && clInVs.Count == 0
                    ? "cl.exe not found on PATH or under VS installs. For C++ builds, run from a Developer Command Prompt or call vcvarsall.bat first."
                    : null),
            Paths = pathInfos,
        };
    }

    private static string? FindOnPath(string exeName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var candidate = Path.Combine(dir.Trim(), exeName); if (File.Exists(candidate)) return candidate; }
            catch { }
        }
        return null;
    }

    private static IEnumerable<string> SafeDirs(string root)
    {
        try { return Directory.GetDirectories(root); }
        catch { return Array.Empty<string>(); }
    }
}
