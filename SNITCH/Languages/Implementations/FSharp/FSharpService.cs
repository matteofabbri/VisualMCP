using Snitch.Workspace;

namespace Snitch.Languages.FSharp;

/// <summary>Discovery and orchestration over the solution's F# files.</summary>
public interface IFSharpService
{
    /// <summary>What the F# files declare: modules, types, functions, opens and finding counts.</summary>
    Task<FSharpScanResult> InventoryAsync(string? path, int maxFiles);

    /// <summary>The findings of the rule set, filtered by severity and rule id.</summary>
    Task<FSharpScanResult> AnalyzeAsync(string? path, string minSeverity, string? rule, int maxFiles, int maxFindings);
}

public sealed class FSharpService : IFSharpService
{
    private static readonly string[] ExcludedDirectories =
    [
        "bin", "obj", ".git", ".vs", ".idea", ".visualMCP", "node_modules", "dist", "build", "out",
        "coverage", "packages", ".paket", ".artifacts",
    ];

    private readonly IRoslynWorkspace _workspace;

    public FSharpService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<FSharpScanResult> InventoryAsync(string? path, int maxFiles)
    {
        maxFiles = Math.Clamp(maxFiles, 1, 20_000);
        var (root, files, truncated) = Discover(path, maxFiles);

        var entries = new List<FSharpFileRow>();
        var totalFindings = 0;

        foreach (var file in files)
        {
            var analysis = await AnalyzeFileAsync(file);
            if (analysis is null) continue;

            totalFindings += analysis.Findings.Count;
            entries.Add(new FSharpFileRow(
                Relative(root, file),
                analysis.Lines,
                analysis.Modules.Take(50).ToList(),
                analysis.Types.Take(50).ToList(),
                analysis.Functions.Take(50).ToList(),
                analysis.Opens.Count,
                analysis.Findings.Count));
        }

        return new FSharpInventoryResult
        {
            Root = root,
            FileCount = entries.Count,
            Truncated = truncated,
            MaxFiles = maxFiles,
            TotalFindings = totalFindings,
            Files = entries,
            Hint = "analyze_fsharp lists the findings themselves; fsharp_files is the declaration inventory " +
                   "F# has no symbol index for.",
        };
    }

    public async Task<FSharpScanResult> AnalyzeAsync(
        string? path, string minSeverity, string? rule, int maxFiles, int maxFindings)
    {
        var severity = (minSeverity ?? "info").Trim().ToLowerInvariant();
        if (severity is not ("info" or "warning" or "error"))
            return new FSharpScanFailure { Error = "minSeverity must be info, warning or error." };

        var ruleId = string.IsNullOrWhiteSpace(rule) ? null : rule.Trim().ToUpperInvariant();
        if (ruleId is not null && !FSharpAnalyzer.Rules.ContainsKey(ruleId))
            return new FSharpScanFailure
            {
                Error = $"Unknown rule '{rule}'.",
                Rules = FSharpAnalyzer.Rules
                    .Select(pair => new FSharpRuleRow(pair.Key, pair.Value))
                    .ToList(),
            };

        maxFiles = Math.Clamp(maxFiles, 1, 20_000);
        maxFindings = Math.Clamp(maxFindings, 1, 5_000);

        var (root, files, truncated) = Discover(path, maxFiles);
        var findings = new List<FSharpFinding>();
        var analyzed = 0;

        foreach (var file in files)
        {
            var analysis = await AnalyzeFileAsync(file);
            if (analysis is null) continue;
            analyzed++;

            foreach (var finding in analysis.Findings)
            {
                if (Rank(finding.Severity) < Rank(severity)) continue;
                if (ruleId is not null && finding.RuleId != ruleId) continue;
                findings.Add(finding with { File = Relative(root, file) });
            }
        }

        var shown = findings.Take(maxFindings).ToList();
        return new FSharpAnalyzeResult
        {
            Root = root,
            FilesAnalyzed = analyzed,
            FilesTruncated = truncated,
            MinSeverity = severity,
            Rule = ruleId,
            FindingCount = findings.Count,
            Counts = new SeverityCounts(
                findings.Count(finding => finding.Severity == "error"),
                findings.Count(finding => finding.Severity == "warning"),
                findings.Count(finding => finding.Severity == "info")),
            ByRule = findings.GroupBy(finding => finding.RuleId)
                .OrderByDescending(group => group.Count())
                .ToDictionary(group => group.Key, group => group.Count()),
            Findings = shown,
            Truncated = findings.Count > shown.Count,
            Note = "A masked pattern scan, not a language service: F# is not a Roslyn language, so no symbol is " +
                   "resolved and no expression is type-checked. build_project still returns the F# compiler's own " +
                   "FS#### diagnostics.",
        };
    }

    private async Task<FSharpAnalysis?> AnalyzeFileAsync(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length > 2_000_000) return null;
            var text = await File.ReadAllTextAsync(file);
            return FSharpAnalyzer.AnalyzeText(text, file);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    private (string Root, List<string> Files, bool Truncated) Discover(string? path, int maxFiles)
    {
        var root = ResolveRoot(path);
        var files = new List<string>();
        var truncated = false;

        if (File.Exists(root))
        {
            files.Add(root);
            return (Path.GetDirectoryName(root) ?? root, files, false);
        }

        if (!Directory.Exists(root))
            return (root, files, false);

        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var directory = stack.Pop();
            string[] children;
            try { children = Directory.GetDirectories(directory); }
            catch { continue; }

            foreach (var child in children)
            {
                var name = Path.GetFileName(child);
                if (ExcludedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
                if (name.StartsWith(".artifacts", StringComparison.OrdinalIgnoreCase)) continue;
                stack.Push(child);
            }

            string[] entries;
            try { entries = Directory.GetFiles(directory); }
            catch { continue; }

            foreach (var entry in entries)
            {
                if (!FSharpAnalyzer.IsFSharp(entry)) continue;
                if (files.Count >= maxFiles) { truncated = true; break; }
                files.Add(entry);
            }
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        return (root, files, truncated);
    }

    private string ResolveRoot(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) return Path.GetFullPath(path);

        var solutionPath = _workspace.LoadedSolutionPath;
        if (!string.IsNullOrWhiteSpace(solutionPath))
            return Path.GetDirectoryName(solutionPath)!;

        return Directory.GetCurrentDirectory();
    }

    private static string Relative(string root, string file) =>
        Path.GetRelativePath(root, file).Replace('\\', '/');

    private static int Rank(string severity) => severity switch
    {
        "error" => 3,
        "warning" => 2,
        _ => 1,
    };
}
