using ModelContextProtocol.Protocol;
using Snitch.Execution;
using Snitch.IO;
using Snitch.Languages.CSharp.Packages;
using Snitch.Languages.CSharp.Search;
using Snitch.Search;
using VisualMCP.Tools.IO;
using VisualMCP.Tools.Search;
using Xunit;

namespace VisualMCP.Tests;

/// <summary>
/// The higher-level read commands: read_files with line ranges, search_text with detail modes and
/// patterns, read_tree with synopses, build diagnostics with their source line and package
/// inspection with its dependencies. Each test asserts the answer that removes a round-trip.
/// </summary>
public sealed class ReadToolsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vmcp-readtools-" + Guid.NewGuid().ToString("N"));

    public ReadToolsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string Write(string name, string content)
    {
        string path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Text(CallToolResult result) =>
        Assert.IsType<TextContentBlock>(result.Content[0]).Text;

    // ── W1: read_files with line ranges ──────────────────────────────────────

    [Fact]
    public void read_files_reads_whole_files_and_ranges_in_one_call()
    {
        string a = Write("A.cs", "line1\nline2\nline3\nline4\nline5\n");
        string b = Write("B.cs", string.Join("\n", Enumerable.Range(1, 40).Select(i => $"b{i}")) + "\n");
        using var workspace = FakeWorkspace.Create();
        var io = new IoService(workspace);

        var result = ReadFilesTool.ReadFiles(
            io,
            paths: [a],
            ranges:
            [
                new ReadRange { Path = b, FromLine = 10, ToLine = 12 },
                new ReadRange { Path = b, FromLine = 30, ToLine = 31 },
            ]);

        Assert.False(result.IsError ?? false);
        string text = Text(result);
        Assert.Contains("lines 1-5 of 5", text);
        Assert.Contains("line5", text);
        Assert.Contains("lines 10-12 of 40", text);
        Assert.Contains("b10", text);
        Assert.DoesNotContain(": b9", text);
        Assert.Contains("lines 30-31 of 40", text);
        Assert.Contains("b31", text);
        Assert.Contains("Read 3 file(s)", text);
    }

    [Fact]
    public void read_files_drops_a_duplicate_range_and_fails_without_any_input()
    {
        string a = Write("A.txt", "one\ntwo\nthree\n");
        using var workspace = FakeWorkspace.Create();
        var io = new IoService(workspace);

        var range = new ReadRange { Path = a, FromLine = 2, ToLine = 2 };
        var deduped = ReadFilesTool.ReadFiles(io, ranges: [range, new ReadRange { Path = a, FromLine = 2, ToLine = 2 }]);
        Assert.Contains("Read 1 file(s)", Text(deduped));

        var none = ReadFilesTool.ReadFiles(io);
        Assert.True(none.IsError);
        Assert.Contains("at least one path", Text(none));
    }

    [Fact]
    public void a_range_past_the_end_of_the_file_is_empty_not_an_exception()
    {
        string a = Write("A.txt", "one\ntwo\n");
        using var workspace = FakeWorkspace.Create();
        var io = new IoService(workspace);

        var file = io.ReadFile(a, 10, 20);
        Assert.Null(file.Error);
        Assert.Equal(0, file.ReturnedLines);
        Assert.Equal(2, file.TotalLines);

        var result = ReadFilesTool.ReadFiles(io, ranges: [new ReadRange { Path = a, FromLine = 10, ToLine = 20 }]);
        Assert.Contains("no lines in the requested range", Text(result));
    }

    // ── W2: search_text detail modes and patterns ────────────────────────────

    private const string ManuscriptSource = """
        namespace Probe.Domain;

        /// <summary>Tracks a manuscript through the workflow.</summary>
        public sealed class Manuscript
        {
            /// <summary>Changes the stage.</summary>
            public void Submit(string title)
            {
                var normalized = title.Trim();
                Stage = normalized;
            }

            public string Stage { get; private set; } = "";
        }

        public enum Stage { Draft, Review, Published }
        """;

    [Fact]
    public async Task search_text_lines_with_several_patterns_returns_a_section_per_pattern()
    {
        using var workspace = FakeWorkspace.Create(("Manuscript.cs", ManuscriptSource));
        var result = await SearchTextTool.SearchText(
            new SearchTextService(),
            new CodeSearchService(workspace),
            workspace.RootDirectory,
            pattern: "Submit",
            patterns: ["Published"],
            detail: "lines",
            glob: "*.cs");

        string text = Text(result);
        Assert.Contains("pattern \"Submit\"", text);
        Assert.Contains("pattern \"Published\"", text);
        Assert.Contains("Submit(string title)", text);
        Assert.Contains("Published", text);
    }

    [Fact]
    public async Task search_text_member_returns_the_declaration_with_its_docs()
    {
        using var workspace = FakeWorkspace.Create(("Manuscript.cs", ManuscriptSource));
        var result = await SearchTextTool.SearchText(
            new SearchTextService(),
            new CodeSearchService(workspace),
            workspace.RootDirectory,
            pattern: "normalized",
            detail: "member");

        string text = Text(result);
        Assert.Contains("Probe.Domain.Manuscript", text);
        Assert.Contains("/// <summary>Changes the stage.</summary>", text);
        Assert.Contains("Stage = normalized;", text);
    }

    [Fact]
    public async Task search_text_file_prints_each_file_once_with_its_outline()
    {
        using var workspace = FakeWorkspace.Create(("Manuscript.cs", ManuscriptSource));
        var result = await SearchTextTool.SearchText(
            new SearchTextService(),
            new CodeSearchService(workspace),
            workspace.RootDirectory,
            patterns: ["Submit", "Published"],
            detail: "file",
            glob: "*.cs");

        string text = Text(result);
        Assert.Equal(1, text.Split("=== ").Length - 1);
        Assert.Contains("patterns \"Submit\", \"Published\"", text);
        Assert.Contains("[Submit]", text);
        Assert.Contains("[Published]", text);
        Assert.Contains("outline: class Manuscript (line ", text);
        Assert.Contains("enum Stage (line ", text);
    }

    [Fact]
    public async Task search_text_refuses_an_unknown_detail_mode()
    {
        using var workspace = FakeWorkspace.Create(("Manuscript.cs", ManuscriptSource));
        var result = await SearchTextTool.SearchText(
            new SearchTextService(),
            new CodeSearchService(workspace),
            workspace.RootDirectory,
            pattern: "Stage",
            detail: "bogus");

        Assert.True(result.IsError);
        Assert.Contains("not valid", Text(result));
    }

    // ── W3: read_tree with a per-file synopsis ───────────────────────────────

    [Fact]
    public void read_tree_summary_appends_doc_type_and_heading_synopses()
    {
        Write(Path.Combine("tree", "Foo.cs"), "namespace Probe;\n\n/// <summary>Adds things.</summary>\npublic sealed class Foo { }\n");
        Write(Path.Combine("tree", "Bar.cs"), "namespace Probe;\n\ninternal static class Bar { }\n");
        Write(Path.Combine("tree", "Point.cs"), "namespace Probe;\n\npublic record Point(int X, int Y);\n");
        Write(Path.Combine("tree", "README.md"), "# Handbook\n\nSome text.\n");

        string tree = Path.Combine(_dir, "tree");
        string plain = Text(ReadTreeTool.ReadTree(tree));
        Assert.DoesNotContain("Adds things.", plain);

        string text = Text(ReadTreeTool.ReadTree(tree, summary: true));
        Assert.Contains("— Adds things.", text);
        Assert.Contains("— class Bar", text);
        Assert.Contains("— record Point", text);
        Assert.Contains("— Handbook", text);
        Assert.Contains("Synopses: 4 file(s) described", text);
    }

    // ── W4: build diagnostics carry their source line ────────────────────────

    [Fact]
    public void build_diagnostics_carry_the_offending_line_and_one_line_of_context()
    {
        string file = Write("Broken.cs", "line one\nline two\nvar x = ;\nline four\nline five\n");
        var diagnostics = new List<BuildProjectDiagnostic>
        {
            new(file, 3, 9, "CS1525", "Invalid expression term ';'", "Probe"),
            new(file, 99, 1, "CS0000", "past the end", "Probe"),
            new(Path.Combine(_dir, "missing.cs"), 1, 1, "CS0001", "missing file", "Probe"),
            new(file, null, null, "CS0002", "no line", "Probe"),
        };

        var enriched = BuildProjectService.AttachSourceLines(diagnostics, _dir);

        Assert.Equal(4, enriched.Count);
        Assert.Equal("var x = ;", enriched[0].SourceLine);
        Assert.Equal(3, enriched[0].SourceContext!.Count);
        Assert.Contains("line two", enriched[0].SourceContext![0]);
        Assert.Contains("var x = ;", enriched[0].SourceContext![1]);
        Assert.Contains("line four", enriched[0].SourceContext![2]);
        Assert.Null(enriched[1].SourceLine);
        Assert.Null(enriched[2].SourceLine);
        Assert.Null(enriched[3].SourceLine);
    }

    // ── W5: inspect_package resolves direct dependencies ─────────────────────

    [Fact]
    public void a_nuspec_dependency_group_for_the_chosen_framework_is_used()
    {
        string pkgDir = Path.Combine(_dir, "mypkg");
        Directory.CreateDirectory(Path.Combine(pkgDir, "1.2.3"));
        File.WriteAllText(Path.Combine(pkgDir, "1.2.3", "MyPkg.nuspec"), """
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>MyPkg</id>
                <version>1.2.3</version>
                <dependencies>
                  <group targetFramework=".NETStandard2.0">
                    <dependency id="Alpha" version="1.0.0" />
                    <dependency id="Beta" version="[2.0.0, )" />
                  </group>
                  <group targetFramework="net8.0">
                    <dependency id="Gamma" version="3.0.0" />
                  </group>
                </dependencies>
              </metadata>
            </package>
            """);

        var netstandard = PackageInspectionService.ReadDependencies(pkgDir, "1.2.3", "netstandard2.0");
        Assert.Equal(new[] { "Alpha", "Beta" }, netstandard.Select(d => d.Id).ToArray());
        Assert.Equal("[2.0.0, )", netstandard[1].VersionRange);

        var net8 = PackageInspectionService.ReadDependencies(pkgDir, "1.2.3", "net8.0");
        Assert.Equal("Gamma", Assert.Single(net8).Id);

        var unknownFramework = PackageInspectionService.ReadDependencies(pkgDir, "1.2.3", "weird-tfm");
        Assert.Equal(3, unknownFramework.Count);

        Assert.Empty(PackageInspectionService.ReadDependencies(pkgDir, "9.9.9", "net8.0"));
    }
}
