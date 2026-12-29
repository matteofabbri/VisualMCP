using Snitch.Workspace;

namespace VisualMCP.Startup;

/// <summary>
/// The workspace this process serves: <c>--root &lt;dir&gt;</c>, then <c>VISUALMCP_ROOT</c>, then the
/// directory the client started the server in. ZCode and Claude Code launch a stdio server per
/// session with the project as its working directory, so the fallback is already right for them;
/// the explicit root is for a host that has no project directory (Claude Desktop, an IDE plugin).
/// </summary>
public static class WorkspaceRootOption
{
    /// <summary>The environment variable a host can use instead of <c>--root</c>.</summary>
    public const string EnvironmentVariable = "VISUALMCP_ROOT";

    /// <summary>
    /// True when <paramref name="directory"/> is where a host without a project launches its servers, not a
    /// place someone keeps a solution: the Windows folder (the Claude desktop app starts them in
    /// System32), Program Files, this server's own folder, or a drive or filesystem root. A folder with a
    /// solution directly in it is always a project.
    /// </summary>
    public static bool IsHostDirectory(string directory)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        try
        {
            if (Directory.EnumerateFiles(full, "*.sln").Concat(Directory.EnumerateFiles(full, "*.slnx")).Any())
                return false;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Unreadable: decide on the path alone.
        }

        if (string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase)) return true;

        string[] hosts =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            AppContext.BaseDirectory,
        ];
        return hosts.Any(host => WorkspacePath.IsWithin(host, full));
    }

    /// <summary>The configured root, absolute, or null when the working directory is the answer.</summary>
    /// <exception cref="ArgumentException">The argument is present without a value.</exception>
    /// <exception cref="DirectoryNotFoundException">The path is not an existing directory.</exception>
    public static string? Resolve(string[] args)
    {
        string? configured = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--root", StringComparison.Ordinal))
            {
                if (i + 1 >= args.Length)
                    throw new ArgumentException("--root needs a directory: --root <path>.");

                configured = args[i + 1];
                i++;
            }
            else if (args[i].StartsWith("--root=", StringComparison.Ordinal))
            {
                configured = args[i]["--root=".Length..];
            }
        }

        configured ??= Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(configured)) return null;

        var full = Path.GetFullPath(configured);
        if (!Directory.Exists(full))
            throw new DirectoryNotFoundException($"The workspace root '{full}' does not exist.");

        return full;
    }
}
