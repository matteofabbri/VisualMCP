using System.Text.RegularExpressions;
using VisualMCP.Analysis;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The skills are instructions an agent follows literally, so they are checked against the build: every
/// tool they name exists, every link resolves, the AGENTS.md block is the skill's own text, and the
/// documents state the real number of tools.
/// </summary>
public sealed partial class SkillDocumentTests
{
    /// <summary>Set to 1 to rewrite <c>hooks/agents-block.md</c> from the skill instead of comparing it.</summary>
    private const string UpdateVariable = "VISUALMCP_UPDATE_AGENTS_BLOCK";

    // REA's tools, and the names in the skills that are values rather than tools.
    private static readonly HashSet<string> NotOurTools = new(StringComparer.Ordinal)
    {
        "inspect_managed_artifact", "inspect_managed_members", "compare_managed_members",
        "import_managed_reconstruction", "decompile_all", "batch_decompile",
        "observe_native_calls", "observe_native_ui",
    };

    [Fact]
    public void Every_tool_a_skill_names_exists()
    {
        if (Root() is not { } root) return;

        var known = ToolCatalogue.Entries().Select(tool => tool.WireName).ToHashSet(StringComparer.Ordinal);
        var unknown = new List<string>();

        foreach (var file in Documents(root))
        {
            var text = File.ReadAllText(file);
            var names = CodeSpan().Matches(text).Select(match => match.Groups["name"].Value)
                .Concat(WireName().Matches(text).Select(match => match.Groups["name"].Value));

            unknown.AddRange(names
                .Where(name => !known.Contains(name) && !NotOurTools.Contains(name))
                .Distinct()
                .Select(name => $"{Path.GetRelativePath(root, file)}: {name}"));
        }

        Assert.True(unknown.Count == 0, "Not tools of this build:\n" + string.Join("\n", unknown));
    }

    [Fact]
    public void Every_relative_link_in_a_skill_resolves()
    {
        if (Root() is not { } root) return;

        var broken = Documents(root)
            .SelectMany(file => Link().Matches(File.ReadAllText(file))
                .Select(match => match.Groups["target"].Value)
                .Where(target => !target.Contains("://", StringComparison.Ordinal))
                .Select(target => target.Split('#')[0])
                .Where(target => target.Length > 0)
                .Select(target => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, target)))
                .Where(target => !File.Exists(target) && !Directory.Exists(target))
                .Select(target => $"{Path.GetRelativePath(root, file)} -> {target}"))
            .ToList();

        Assert.True(broken.Count == 0, "Broken links:\n" + string.Join("\n", broken));
    }

    [Fact]
    public void The_agents_block_is_generated_from_the_skill()
    {
        if (Root() is not { } root) return;

        var skill = Read(Path.Combine(root, "skills", "visualmcp", "SKILL.md"));
        var shared = Shared().Match(skill);
        Assert.True(shared.Success, "SKILL.md has no shared:begin/shared:end part.");

        var expected =
            "<!-- VisualMCP:begin (managed by the VisualMCP installer; changes inside this block are overwritten) -->\n" +
            "## VisualMCP - C# / .NET work\n\n" +
            "`VisualMCP` (MCP server, Roslyn-based) is installed on this machine. Its `visualmcp` skill holds this\n" +
            "text plus one reference per area: analysis, Razor and XAML, debugging, profiling, containers, GitHub.\n" +
            "`REA` (`mcp__rea__*`), installed alongside, owns binary and .NET decompilation. If its tools are\n" +
            "absent, restart the client; if REA is missing, run `scripts\\install-rea.ps1` (or `scripts/install-rea.sh`).\n\n" +
            Heading().Replace(shared.Groups["text"].Value.Trim('\n'), "### ") +
            "\n<!-- VisualMCP:end -->\n";

        var path = Path.Combine(root, "hooks", "agents-block.md");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
            File.WriteAllText(path, expected);

        Assert.True(expected == Read(path),
            $"hooks/agents-block.md is not what SKILL.md says. Edit the skill, then run this test with {UpdateVariable}=1.");
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/README.md")]
    [InlineData("docs/help.md")]
    [InlineData("docs/tools.md")]
    public void The_documents_state_the_real_number_of_tools(string document)
    {
        if (Root() is not { } root) return;

        var count = ToolCatalogue.Entries().Count;
        var stated = ToolCount().Matches(Read(Path.Combine(root, document)))
            .Select(match => int.Parse(match.Groups["count"].Value))
            .ToList();

        Assert.NotEmpty(stated);
        Assert.All(stated, value => Assert.Equal(count, value));
    }

    private static IEnumerable<string> Documents(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, "skills"), "*.md", SearchOption.AllDirectories);

    // The working copy can have CRLF; the comparison is about the words.
    private static string Read(string path) => File.ReadAllText(path).Replace("\r\n", "\n");

    /// <summary>The checkout this build came from, or null for an out-of-tree build, which has nothing to check.</summary>
    private static string? Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "skills", "visualmcp", "SKILL.md")))
                return directory.FullName;
        }

        return null;
    }

    // `find_symbol`, `board_move{status: ...}`: a code span that starts with a snake_case name.
    [GeneratedRegex(@"`(?<name>[a-z][a-z0-9]*(?:_[a-z0-9]+)+)(?=[`{])")]
    private static partial Regex CodeSpan();

    [GeneratedRegex(@"mcp__VisualMCP__(?<name>[a-z][a-z0-9_]*)")]
    private static partial Regex WireName();

    [GeneratedRegex(@"\]\((?<target>[^)\s]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"<!-- shared:begin[^\n]*-->\n(?<text>.*?)<!-- shared:end -->", RegexOptions.Singleline)]
    private static partial Regex Shared();

    [GeneratedRegex(@"^## ", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"\b(?<count>\d{3}) (?:tools|in this revision)\b")]
    private static partial Regex ToolCount();
}
