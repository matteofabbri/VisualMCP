using System.Text;
using Snitch.Platform;

namespace Snitch.Execution;

/// <summary>
/// A command written to a temporary script, with the executable and arguments that run it in the chosen
/// shell. The file is what lets multi-line text, quotes and nested shells work as written.
/// </summary>
public sealed record ShellScript(string Kind, string Executable, string Arguments, string FilePath)
{
    /// <summary>Writes the script. <c>Error</c> says why the shell cannot be used here; nothing is written then.</summary>
    public static async Task<(ShellScript? Script, string? Error)> CreateAsync(string command, string? shell, string filePrefix)
    {
        var kind = string.IsNullOrWhiteSpace(shell) ? HostSystem.DefaultShell : shell.Trim().ToLowerInvariant();
        if (kind is not ("powershell" or "pwsh" or "cmd" or "bash"))
            return (null, $"Unsupported shell '{shell}'. Use 'powershell', 'pwsh', 'cmd' or 'bash'.");

        // cmd.exe and Windows PowerShell exist only on Windows; refuse them up front
        // instead of failing at spawn time with an opaque "file not found".
        if (kind is "cmd" or "powershell" && !HostSystem.IsWindows)
            return (null, $"The '{kind}' shell exists only on Windows. On this platform use 'bash' (the default) or 'pwsh'.");

        var bash = kind == "bash" ? ResolveBash() : null;
        if (kind == "bash" && bash is null)
            return (null, HostSystem.IsWindows
                ? "bash was not found. Install Git for Windows or add bash to PATH."
                : "bash was not found. Install bash or add its directory to PATH.");

        var ext = kind switch { "cmd" => ".cmd", "bash" => ".sh", _ => ".ps1" };
        var path = Path.Combine(Path.GetTempPath(), $"{filePrefix}-cmd-{Guid.NewGuid():N}{ext}");
        await File.WriteAllTextAsync(path, command, new UTF8Encoding(encoderShouldEmitUTF8Identifier: kind != "bash"));

        var powershellArguments = $"-ExecutionPolicy Bypass -NoProfile -NonInteractive -File \"{path}\"";
        var script = kind switch
        {
            "cmd" => new ShellScript(kind, "cmd.exe", $"/c \"{path}\"", path),
            "pwsh" => new ShellScript(kind, HostSystem.IsWindows ? "pwsh.exe" : "pwsh", powershellArguments, path),
            "bash" => new ShellScript(kind, bash!, $"\"{path.Replace('\\', '/')}\"", path),
            _ => new ShellScript(kind, "powershell.exe", powershellArguments, path),
        };
        return (script, null);
    }

    public void Delete()
    {
        try { File.Delete(FilePath); } catch { /* best-effort */ }
    }

    private static string? ResolveBash()
    {
        // Git for Windows installs bash in a well-known place; on the other
        // platforms it is a system binary with a fixed location.
        string[] known = HostSystem.IsWindows
            ?
            [
                @"C:\Program Files\Git\bin\bash.exe",
                @"C:\Program Files\Git\usr\bin\bash.exe",
                @"C:\Program Files (x86)\Git\bin\bash.exe",
            ]
            :
            [
                "/bin/bash",
                "/usr/bin/bash",
                "/usr/local/bin/bash",
            ];
        foreach (var p in known)
            if (File.Exists(p)) return p;

        var fileName = HostSystem.IsWindows ? "bash.exe" : "bash";
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { var candidate = Path.Combine(dir.Trim(), fileName); if (File.Exists(candidate)) return candidate; }
            catch { /* best-effort: an unreadable PATH entry */ }
        }
        return null;
    }
}
