namespace Snitch.Workspace;

/// <summary>
/// Path arithmetic for the workspace boundary: whether a path belongs to the directory a server was
/// started on. One VisualMCP process serves one workspace, so this is what a solution outside that
/// directory is measured against.
/// </summary>
public static class WorkspacePath
{
    /// <summary>
    /// Windows paths are case-insensitive; on Unix a different case is a different directory.
    /// </summary>
    private static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>
    /// The workspace a solution belongs to when the client named none: the repository that contains it
    /// (the nearest folder with a <c>.git</c>), so the board and the store are the ones a session started
    /// in that repository uses. Without a repository, or when it is the user profile or a drive root
    /// (dotfiles kept in git), it is the solution's own folder.
    /// </summary>
    public static string RepositoryRootOf(string solutionPath)
    {
        var own = Path.GetDirectoryName(Path.GetFullPath(solutionPath))!;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        for (var directory = new DirectoryInfo(own); directory?.Parent is not null; directory = directory.Parent)
        {
            if (directory.FullName.Equals(home, Comparison)) break;

            // A worktree and a submodule have a .git file instead of a folder.
            var git = Path.Combine(directory.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git)) return directory.FullName;
        }

        return own;
    }

    /// <summary>
    /// True when <paramref name="path"/> is <paramref name="root"/> itself or lives beneath it,
    /// with the platform's own case rule.
    /// </summary>
    public static bool IsWithin(string? root, string? path)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(path)) return false;

        string fullRoot, fullPath;
        try
        {
            fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        if (fullPath.Equals(fullRoot, Comparison)) return true;

        // A root that is itself a drive/filesystem root ("C:\", "/") already ends with a separator:
        // appending another one would turn "C:\" into "C:\\" and match nothing.
        var prefix = Path.EndsInDirectorySeparator(fullRoot)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        return fullPath.StartsWith(prefix, Comparison)
            || fullPath.StartsWith(fullRoot + Path.AltDirectorySeparatorChar, Comparison);
    }
}
