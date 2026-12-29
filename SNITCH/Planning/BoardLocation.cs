namespace Snitch.Planning;

/// <summary>
/// Where a project's board lives: <c>board/</c> inside the folder the project keeps for its coding
/// assistant — <c>.claude</c>, <c>.zcode</c>, or the one another tool uses — beside the rules and the
/// other text files the assistant reads there.
/// </summary>
/// <remarks>
/// A project can have several of those folders and must still have ONE board, whichever assistant asks.
/// So the answer depends on what is on disk, never on the client: the folder that already holds a board
/// wins; otherwise the first assistant folder does (<c>.claude</c>, <c>.zcode</c>, then the others by
/// name); a project with none gets <c>.claude</c>.
/// </remarks>
internal static class BoardLocation
{
    public const string FolderName = "board";

    /// <summary>The assistants whose folder is known by name, in the order they are preferred.</summary>
    private static readonly string[] Known = [".claude", ".zcode"];

    /// <summary>Dot-folders that belong to something else, whatever they contain.</summary>
    private static readonly string[] NotAssistants = [".git", ".github", ".vs", ".vscode", ".idea", ".visualMCP"];

    /// <summary>What an assistant's folder is recognised by when its name is not a known one.</summary>
    private static readonly string[] InstructionFolders = ["rules", "skills", "commands", "agents"];

    private static readonly string[] InstructionFiles = ["AGENTS.md", "CLAUDE.md"];

    /// <summary>The board folder of the project at <paramref name="projectRoot"/>; it may not exist yet.</summary>
    public static string Resolve(string projectRoot)
    {
        var folders = DotFolders(projectRoot);

        // Any folder that holds a board counts here, even one that no longer looks like an assistant's:
        // losing its rules must not lose the board.
        return Boards(folders).FirstOrDefault()
               ?? BoardIn(folders.FirstOrDefault(IsAssistant) ?? Path.Combine(projectRoot, Known[0]));
    }

    /// <summary>The boards of the project other than <paramref name="chosen"/>: copies nobody reads.</summary>
    public static IEnumerable<string> Others(string projectRoot, string chosen) =>
        Boards(DotFolders(projectRoot)).Where(board => !string.Equals(board, chosen, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Boards(IEnumerable<string> folders) =>
        folders.Select(BoardIn).Where(BoardFolder.HoldsBoard);

    private static string BoardIn(string folder) => Path.Combine(folder, FolderName);

    private static List<string> DotFolders(string projectRoot) =>
        Directory.EnumerateDirectories(projectRoot, ".*")
            .Where(folder => Path.GetFileName(folder).StartsWith('.')
                             && !NotAssistants.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase))
            .OrderBy(Rank)
            .ThenBy(folder => folder, StringComparer.Ordinal)
            .ToList();

    private static int Rank(string folder)
    {
        var index = Array.FindIndex(Known, name => name.Equals(Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase));
        return index < 0 ? Known.Length : index;
    }

    private static bool IsAssistant(string folder) =>
        Rank(folder) < Known.Length
        || InstructionFolders.Any(name => Directory.Exists(Path.Combine(folder, name)))
        || InstructionFiles.Any(name => File.Exists(Path.Combine(folder, name)));
}
