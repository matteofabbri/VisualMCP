using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.ComponentModel;
using System.Text;
using Snitch.Languages.CSharp.Search;
using Snitch.Search;
using VisualMCP.Formatting;

namespace VisualMCP.Tools.Search;

[McpServerToolType]
public static class SearchTextTool
{
    [McpServerTool(Name = "search_text"), Description(
        "Regex text search across files under a directory (grep-like) with ONE tool and three answer shapes via detail: " +
        "\"lines\" (default) returns numbered matching lines with optional context (a '>' marks each matching line) — " +
        "the shape for logs, configs and any non-.NET file; \"member\" returns the declaration that contains each match " +
        "(method/property/field/type with its XML docs; a line window for files outside the solution) — the search_code " +
        "answer, so a search never needs a read_file after it; \"file\" returns each matching file once, with its " +
        "matching lines and its top-level outline — the 'which file do I open?' answer. patterns[] runs several regexes " +
        "in one call. Works on ANY files — C/C++ headers, configs, logs, non-.NET sources — so use it INSTEAD OF a shell " +
        "'cd … && grep'. For C# symbols prefer read_symbol / find_symbol / find_references; for free-text words in the " +
        "solution use text_index.")]
    public static async Task<CallToolResult> SearchText(
        ISearchTextService search,
        ICodeSearchService code,
        [Description("Directory (or single file) to search in.")] string path,
        [Description("Regex pattern to search for. Omit when patterns is given.")] string? pattern = null,
        [Description("Several regex patterns searched in one call — use this instead of calling search_text once per pattern.")] string[]? patterns = null,
        [Description("Answer shape: 'lines' (default: matching lines + context), 'member' (the declaration that contains each match, with its XML docs), 'file' (each matching file once, with matching lines and top-level outline).")] string detail = "lines",
        [Description("Glob filter for file names, e.g. '*.h' or '*' (default: '*' for lines/file, '*.cs' for member).")] string? glob = null,
        [Description("Recurse into subdirectories (default: true).")] bool recursive = true,
        [Description("Case-insensitive match (default: false).")] bool ignoreCase = false,
        [Description("Maximum matches to return (default: 200 for lines/file, 100 for member).")] int? maxMatches = null,
        [Description("Lines of context before/after each match (0-10, default: 0; detail=lines/file).")] int contextLines = 0,
        [Description("Total output budget in characters (2000-180000, default 60000; detail=member only).")] int maxChars = 60_000,
        CancellationToken cancellationToken = default)
    {
        var patternList = new List<string>();
        if (!string.IsNullOrWhiteSpace(pattern)) patternList.Add(pattern.Trim());
        foreach (string? extra in patterns ?? [])
        {
            if (!string.IsNullOrWhiteSpace(extra)) patternList.Add(extra.Trim());
        }

        patternList = patternList.Distinct(StringComparer.Ordinal).ToList();
        if (patternList.Count == 0)
        {
            return ToolText.Fail("search_text needs a pattern (or patterns).");
        }

        string mode = string.IsNullOrWhiteSpace(detail) ? "lines" : detail.Trim().ToLowerInvariant();
        if (mode is not ("lines" or "member" or "file"))
        {
            return ToolText.Fail($"detail '{detail}' is not valid. Use 'lines', 'member' or 'file'.");
        }

        string effectiveGlob = string.IsNullOrWhiteSpace(glob) ? (mode == "member" ? "*.cs" : "*") : glob;

        if (mode == "member")
        {
            var memberOutput = new StringBuilder();
            foreach (string item in patternList)
            {
                var result = await code.RunAsync(
                    item, path, effectiveGlob, ignoreCase, maxMatches ?? 100, maxChars, 8, cancellationToken);
                if (result.Error is not null) return ToolText.Fail(result.Error);
                if (memberOutput.Length > 0) memberOutput.Append("\n\n");
                memberOutput.Append(SearchCodeTool.Render(result));
            }

            return ToolText.Ok(memberOutput.ToString());
        }

        if (mode == "file")
        {
            return SearchByFile(search, patternList, path, effectiveGlob, recursive, ignoreCase, maxMatches ?? 200, contextLines);
        }

        var output = new StringBuilder();
        foreach (string item in patternList)
        {
            var result = EngineJson.As<EngineTextSearch>(
                search.Run(item, path, effectiveGlob, recursive, ignoreCase, maxMatches ?? 200, contextLines));
            if (result.Error is not null) return ToolText.Fail(result.Error);
            if (output.Length > 0) output.Append("\n\n");
            output.Append(RenderLines(result));
        }

        return ToolText.Ok(output.ToString().TrimEnd('\n'));
    }

    private static string RenderLines(EngineTextSearch result)
    {
        var builder = new StringBuilder();
        builder.Append($"pattern \"{result.Pattern}\" in {result.Path} (glob {result.Glob}, recursive {result.Recursive.ToString().ToLowerInvariant()}) — ")
               .Append(result.MatchCount).Append(" match(es) in ")
               .Append(result.FilesWithMatches).Append(" of ").Append(result.FilesScanned).Append(" file(s)");
        if (result.Truncated) builder.Append(" — TRUNCATED at maxMatches");
        builder.Append('\n');

        string? currentFile = null;
        foreach (var match in result.Matches ?? [])
        {
            if (match.File != currentFile)
            {
                builder.Append('\n').Append(match.File).Append('\n');
                currentFile = match.File;
            }

            if (match.Context is { Count: > 0 })
            {
                foreach (var line in match.Context)
                    builder.Append(line.Line == match.Line ? '>' : ' ')
                           .Append(line.Line.ToString().PadLeft(5)).Append(": ")
                           .Append(line.Text).Append('\n');
            }
            else
            {
                builder.Append('>')
                       .Append(match.Line.ToString().PadLeft(5)).Append(": ")
                       .Append(match.Text).Append('\n');
            }
        }

        return builder.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// detail="file": every matching file appears once, with its matching lines (tagged with the
    /// pattern when several were given) and its top-level outline, so the next call is the file to
    /// open rather than a list of line numbers to guess from.
    /// </summary>
    private static CallToolResult SearchByFile(
        ISearchTextService search,
        List<string> patterns,
        string path,
        string glob,
        bool recursive,
        bool ignoreCase,
        int maxMatches,
        int contextLines)
    {
        var fileOrder = new List<string>();
        var byFile = new Dictionary<string, List<(string Pattern, EngineTextMatch Match)>>(StringComparer.OrdinalIgnoreCase);
        int filesScanned = 0;
        bool truncated = false;
        bool multi = patterns.Count > 1;

        foreach (string item in patterns)
        {
            var result = EngineJson.As<EngineTextSearch>(
                search.Run(item, path, glob, recursive, ignoreCase, maxMatches, contextLines));
            if (result.Error is not null) return ToolText.Fail(result.Error);

            filesScanned = Math.Max(filesScanned, result.FilesScanned);
            truncated |= result.Truncated;

            foreach (var match in result.Matches ?? [])
            {
                string file = match.File ?? string.Empty;
                if (!byFile.TryGetValue(file, out var list))
                {
                    list = [];
                    byFile[file] = list;
                    fileOrder.Add(file);
                }

                list.Add((item, match));
            }
        }

        fileOrder.Sort(StringComparer.OrdinalIgnoreCase);
        int totalMatches = byFile.Values.Sum(list => list.Count);

        var builder = new StringBuilder();
        builder.Append(multi
                ? $"patterns {string.Join(", ", patterns.Select(p => $"\"{p}\""))}"
                : $"pattern \"{patterns[0]}\"")
               .Append($" in {path} (glob {glob}, recursive {recursive.ToString().ToLowerInvariant()}) — ")
               .Append(totalMatches).Append(" match(es) in ")
               .Append(byFile.Count).Append(" of ").Append(filesScanned).Append(" file(s)");
        if (truncated) builder.Append(" — TRUNCATED at maxMatches");
        builder.Append('\n');

        foreach (string file in fileOrder)
        {
            var matches = byFile[file];
            builder.Append('\n').Append("=== ").Append(file).Append(" — ")
                   .Append(matches.Count).Append(matches.Count == 1 ? " match" : " matches").Append('\n');
            foreach (var (pattern, match) in matches)
            {
                builder.Append('>').Append(match.Line.ToString().PadLeft(5)).Append(": ").Append(match.Text);
                if (multi) builder.Append("   [").Append(pattern).Append(']');
                builder.Append('\n');
            }

            var outline = FileOutline.Lines(file, 20);
            if (outline.Count > 0)
            {
                builder.Append("outline: ").Append(string.Join(", ", outline)).Append('\n');
            }
        }

        if (fileOrder.Count == 0) builder.Append("\nNo match.\n");

        return ToolText.Ok(builder.ToString().TrimEnd('\n'));
    }
}
