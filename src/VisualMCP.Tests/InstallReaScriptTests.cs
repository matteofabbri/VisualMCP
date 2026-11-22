using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The REA dependency step of the installers (scripts/install-rea.ps1) is the one piece of
/// the install that touches the network, the client configuration and a private tools
/// folder, so its decision logic is pinned here: a machine with nothing installed is told
/// what a run would download, and the remove mode undoes exactly what the script created
/// while leaving VisualMCP's own registration alone. Windows-only: the POSIX counterpart
/// delegates to this same script on Windows, and the rest of its logic needs Linux/macOS.
/// </summary>
public sealed class InstallReaScriptTests
{
    private const string PowerShell = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe";

    [Fact]
    public void Check_on_a_machine_without_node_plans_the_download_and_writes_nothing()
    {
        var script = FindInstallReaScript();
        if (script is null) return;

        using var sandbox = new Sandbox();
        var profile = Directory.CreateDirectory(Path.Combine(sandbox.Root, "profile")).FullName;
        var localAppData = Directory.CreateDirectory(Path.Combine(sandbox.Root, "local")).FullName;

        // PATH without node/npm/rea: the script must say what it would fetch, not fetch it.
        var (exitCode, output) = Run(script, new Dictionary<string, string>
        {
            ["LOCALAPPDATA"] = localAppData,
            ["USERPROFILE"] = profile,
            ["PATH"] = Environment.GetFolderPath(Environment.SpecialFolder.System),
        }, "-Check");

        Assert.Equal(2, exitCode);
        Assert.Contains("would download Node.js", output, StringComparison.OrdinalIgnoreCase);
        Assert.False(Directory.Exists(Path.Combine(localAppData, "VisualMCP")),
            "a check run must not create the tools folder");
    }

    [Fact]
    public void Remove_drops_what_the_script_created_and_keeps_the_visualmcp_entry()
    {
        var script = FindInstallReaScript();
        if (script is null) return;

        using var sandbox = new Sandbox();
        var profile = Directory.CreateDirectory(Path.Combine(sandbox.Root, "profile")).FullName;
        var localAppData = Directory.CreateDirectory(Path.Combine(sandbox.Root, "local")).FullName;

        var configDirectory = Directory.CreateDirectory(Path.Combine(profile, ".zcode", "cli")).FullName;
        var configPath = Path.Combine(configDirectory, "config.json");
        File.WriteAllText(configPath, JsonSerializer.Serialize(new
        {
            mcp = new
            {
                servers = new
                {
                    VisualMCP = new { type = "stdio", command = @"C:\app\VisualMCP.exe" },
                    rea = new { type = "stdio", command = @"C:\node\node.exe", args = new[] { "rea.mjs", "mcp" } },
                },
            },
        }));

        // What a successful private install leaves behind: the package and its Node.
        var reaScript = Path.Combine(localAppData, "VisualMCP", "tools", "rea",
            "node_modules", "rea-agents", "scripts", "rea.mjs");
        Directory.CreateDirectory(Path.GetDirectoryName(reaScript)!);
        File.WriteAllText(reaScript, "// installed");
        var nodeDirectory = Path.Combine(localAppData, "VisualMCP", "tools", "node-v24.22.1-win-x64");
        Directory.CreateDirectory(nodeDirectory);
        File.WriteAllText(Path.Combine(nodeDirectory, "node.exe"), "stub");

        var (exitCode, output) = Run(script, new Dictionary<string, string>
        {
            ["LOCALAPPDATA"] = localAppData,
            ["USERPROFILE"] = profile,
        }, "-Remove");

        Assert.Equal(0, exitCode);
        Assert.Contains("removed mcp.servers.rea", output, StringComparison.OrdinalIgnoreCase);

        using var config = JsonDocument.Parse(File.ReadAllText(configPath));
        var servers = config.RootElement.GetProperty("mcp").GetProperty("servers");
        Assert.True(servers.TryGetProperty("VisualMCP", out _), "the VisualMCP registration must survive");
        Assert.False(servers.TryGetProperty("rea", out _), "the rea registration must be gone");

        Assert.False(Directory.Exists(Path.Combine(localAppData, "VisualMCP", "tools", "rea")));
        Assert.False(Directory.Exists(nodeDirectory));
    }

    /// <summary>
    /// The script under the repository's scripts folder, or null when this checkout could
    /// not be located (an out-of-tree build): the test then does nothing rather than fail
    /// for a path it cannot prove.
    /// </summary>
    private static string? FindInstallReaScript()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(PowerShell)) return null;

        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
            {
                var candidate = Path.Combine(directory.FullName, "scripts", "install-rea.ps1");
                if (File.Exists(candidate)) return candidate;
            }
        }

        return null;
    }

    private static (int ExitCode, string Output) Run(
        string script, IReadOnlyDictionary<string, string> environment, string mode)
    {
        var start = new ProcessStartInfo(PowerShell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, mode })
            start.ArgumentList.Add(argument);

        // The sandbox decides the environment: inherit nothing that could point at a real
        // profile, a real tools folder or a runnable rea on PATH.
        start.Environment.Clear();
        foreach (var pair in environment) start.Environment[pair.Key] = pair.Value;
        start.Environment["SystemRoot"] = Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
        start.Environment["PROCESSOR_ARCHITECTURE"] = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "AMD64";

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(60_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"install-rea.ps1 {mode} did not finish in 60 s");
        }

        return (process.ExitCode, stdout + stderr);
    }

    /// <summary>A private directory tree removed when the test ends.</summary>
    private sealed class Sandbox : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("vmcp-install-rea-").FullName;

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
