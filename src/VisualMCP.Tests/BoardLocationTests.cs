using System.Text.Json;
using Snitch.Planning;
using Snitch.Storage;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// Where the board lives: the project's assistant folder, one board however many of those folders there
/// are, and the board an older build kept under <c>.visualMCP/</c> moved there with nothing lost.
/// </summary>
public sealed class BoardLocationTests
{
    private static BoardService Open(FakeWorkspace workspace) => new(new VisualMcpStore(workspace));

    private static FakeWorkspace NewWorkspace() => FakeWorkspace.Create(("C.cs", "internal class C { }"));

    private static string BoardIn(FakeWorkspace workspace, string folder) =>
        Path.Combine(workspace.RootDirectory, folder, "board");

    private static async Task<int> Add(BoardService board, string title) =>
        ResultAssert.Wire(await board.AddAsync(title, null, null, null, null, null)).GetProperty("id").GetInt32();

    private static async Task<JsonElement> List(BoardService board) =>
        ResultAssert.Wire(await board.ListAsync(null, null, null, null, null));

    private static void WriteCard(string board, int id, string title)
    {
        Directory.CreateDirectory(Path.Combine(board, "cards"));
        File.WriteAllText(Path.Combine(board, "cards", $"{id}-card.md"), $"---\nid: {id}\ntitle: {title}\nstatus: todo\n---\n");
    }

    [Theory]
    [InlineData(new string[0], ".claude")]
    [InlineData(new[] { ".zcode" }, ".zcode")]
    [InlineData(new[] { ".zcode", ".claude" }, ".claude")]
    [InlineData(new[] { ".cursor/rules" }, ".cursor")]
    [InlineData(new[] { ".cursor/rules", ".zcode" }, ".zcode")]
    [InlineData(new[] { ".github/agents", ".vscode", ".cache" }, ".claude")]
    public async Task TheBoardGoesInTheProjectsAssistantFolder(string[] folders, string expected)
    {
        using var workspace = NewWorkspace();
        foreach (var folder in folders) Directory.CreateDirectory(Path.Combine(workspace.RootDirectory, folder));

        await Add(Open(workspace), "First");

        Assert.Single(Directory.GetFiles(Path.Combine(BoardIn(workspace, expected), "cards")));
        Assert.False(Directory.Exists(BoardIn(workspace, ".visualMCP")));
    }

    [Fact]
    public async Task AnAssistantFolderAddedLaterDoesNotStartASecondBoard()
    {
        using var workspace = NewWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.RootDirectory, ".cursor", "rules"));
        await Add(Open(workspace), "First");

        // Another assistant arrives, and the first one's rules go away: the board stays the same one.
        Directory.CreateDirectory(Path.Combine(workspace.RootDirectory, ".claude"));
        Directory.Delete(Path.Combine(workspace.RootDirectory, ".cursor", "rules"));

        Assert.Equal(2, await Add(Open(workspace), "Second"));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(BoardIn(workspace, ".cursor"), "cards")).Length);
        Assert.False(Directory.Exists(BoardIn(workspace, ".claude")));
    }

    [Fact]
    public async Task ABoardInTheStoreMovesToTheAssistantFolder()
    {
        using var workspace = NewWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.RootDirectory, ".zcode"));
        var old = BoardIn(workspace, ".visualMCP");
        WriteCard(old, 4, "Kept");
        Directory.CreateDirectory(Path.Combine(old, "memory"));
        File.WriteAllText(Path.Combine(old, "memory", "routing.md"), "---\ntopic: routing\nkind: fact\nversion: 1\n---\nThe note.\n");
        File.WriteAllText(Path.Combine(old, "board.json"), "{\n  \"format\": 1,\n  \"nextId\": 9\n}\n");
        File.WriteAllText(Path.Combine(old, ".lock"), string.Empty);

        var board = Open(workspace);
        var list = await List(board);

        Assert.Equal("Kept", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("title").GetString());
        Assert.False(list.TryGetProperty("problems", out var problems), problems.ToString());
        Assert.Equal(1, ResultAssert.Wire(await board.RecallAsync("routing", null, null, null, false, 10)).GetProperty("count").GetInt32());
        Assert.Equal(9, await Add(board, "Next"));
        Assert.True(File.Exists(Path.Combine(BoardIn(workspace, ".zcode"), "cards", "4-card.md")));
        Assert.False(Directory.Exists(old));
    }

    [Fact]
    public async Task AMoveThatStoppedHalfWayIsFinished()
    {
        using var workspace = NewWorkspace();
        WriteCard(BoardIn(workspace, ".claude"), 1, "Already moved");
        var old = BoardIn(workspace, ".visualMCP");
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "board.json"), "{ \"format\": 1, \"nextId\": 6 }");

        Assert.Equal(6, await Add(Open(workspace), "Next"));
        Assert.False(Directory.Exists(old));
    }

    [Theory]
    [InlineData(".visualMCP")]
    [InlineData(".zcode")]
    public async Task ASecondBoardIsReportedAndNeverMergedOrRemoved(string folder)
    {
        using var workspace = NewWorkspace();
        WriteCard(BoardIn(workspace, ".claude"), 1, "The board");
        WriteCard(BoardIn(workspace, folder), 1, "A stray copy");

        var list = await List(Open(workspace));

        Assert.Equal("The board", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("title").GetString());
        var problem = Assert.Single(list.GetProperty("problems").EnumerateArray()).GetString();
        Assert.StartsWith(BoardIn(workspace, folder), problem, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(BoardIn(workspace, folder), "cards", "1-card.md")));
    }

    [Fact]
    public async Task TheAuditLooksForACardsFilesInTheSolutionFolder()
    {
        using var workspace = NewWorkspace();
        Directory.CreateDirectory(Path.Combine(workspace.RootDirectory, "docs"));
        File.WriteAllText(Path.Combine(workspace.RootDirectory, "docs", "here.md"), "x");
        var board = Open(workspace);
        await board.AddAsync("Paths", "Ship `board_move` in docs/here.md, not docs/gone.md.", null, null, null, null);

        var report = ResultAssert.Wire(await board.AuditAsync(["board_move"], close: false, author: null));

        var card = Assert.Single(report.GetProperty("items").EnumerateArray());
        Assert.Equal(["docs/gone.md"], card.GetProperty("missingPaths").EnumerateArray().Select(path => path.GetString()).ToArray());
    }
}
