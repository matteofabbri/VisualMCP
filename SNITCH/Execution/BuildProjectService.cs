using System.Text.Json;
using System.Text.RegularExpressions;
using Snitch.Languages.CSharp.Analysis;
using Snitch.Workspace;

namespace Snitch.Execution;

public interface IBuildProjectService
{
    Task<BuildProjectResult> RunAsync(string? projectName, string configuration, bool noCopyOutput, bool restore, int timeoutSeconds, bool runAnalyzers = true);
}

public sealed class BuildProjectService : IBuildProjectService
{
    private readonly IRoslynWorkspace _workspace;
    private readonly Languages.CSharp.Analysis.IRunCodeAnalysisService _analysis;

    public BuildProjectService(IRoslynWorkspace workspace, Languages.CSharp.Analysis.IRunCodeAnalysisService analysis)
    {
        _workspace = workspace;
        _analysis = analysis;
    }

    private static readonly Regex DiagnosticLine = new(
        @"^(?<file>.+?)(?:\((?<line>\d+),(?<col>\d+)\))?\s*:\s*(?<severity>error|warning)\s+(?<code>[A-Z]{1,3}\d+)\s*:\s*(?<msg>.+?)(?:\s*\[(?<proj>[^\]]+)\])?$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline);

    public async Task<BuildProjectResult> RunAsync(string? projectName, string configuration, bool noCopyOutput, bool restore, int timeoutSeconds, bool runAnalyzers = true)
    {
        string buildTarget;
        string workingDir;

        var solution = await _workspace.EnsureSolutionLoadedAsync();

        if (projectName is not null)
        {
            if (solution is null)
                return new BuildProjectResult
                {
                    Error = "No solution loaded. Load a solution first, or omit projectName to build a solution file directly.",
                };

            var project = solution.Projects.FirstOrDefault(p => string.Equals(p.Name, projectName, StringComparison.OrdinalIgnoreCase));
            if (project is null) return new BuildProjectResult { Error = $"Project '{projectName}' not found in the solution." };
            if (project.FilePath is null)
                return new BuildProjectResult { Error = $"Project '{projectName}' has no file path on disk." };

            buildTarget = $"\"{project.FilePath}\"";
            workingDir  = Path.GetDirectoryName(project.FilePath)!;
        }
        else if (solution is not null)
        {
            var slnPath = solution.FilePath;
            if (slnPath is null) return new BuildProjectResult { Error = "Solution has no file path. Pass an explicit projectName." };
            buildTarget = $"\"{slnPath}\"";
            workingDir  = Path.GetDirectoryName(slnPath)!;
        }
        else
        {
            return new BuildProjectResult { Error = "No solution loaded and no projectName given. Load a solution first." };
        }

        var parts = new List<string> { "build", buildTarget, "-c", configuration, "--verbosity", "normal" };
        if (!restore) parts.Add("--no-restore");
        if (noCopyOutput)
        {
            // Build into an isolated output tree instead of bin\: the previous global properties
            // (CopyBuildOutputToOutputDirectory=false / SkipCopyBuildProduct=true) skipped the bin
            // copy — so a referencing project could not resolve its dependency from a clean tree —
            // and made incremental rebuilds delete outputs a previous build had produced (the
            // obj/<tfm>/ref assembly and the bin\ copies), failing later calls with CS0006. A
            // dedicated OutputPath leaves bin\ untouched (no lock while an app is running) and
            // keeps every dependency resolvable, because each referenced project's TargetPath
            // moves to the same isolated tree. The path is stable per project+configuration so
            // successive calls stay incremental.
            var buildId = Regex.Replace(
                projectName is not null ? projectName : Path.GetFileName(solution?.FilePath ?? "solution"),
                "[^A-Za-z0-9._-]", "_");
            // Forward slash as the trailing separator: OutputPath needs one, and a backslash
            // would escape the closing quote on the MSBuild command line.
            var outDir = Path.Combine(Path.GetTempPath(), "vmcp-build", $"{buildId}-{configuration}") + "/";
            parts.Add($"/p:OutputPath=\"{outDir}\"");
        }

        var argsStr = string.Join(" ", parts);
        var (exitCode, timedOut, stdout, stderr, elapsed) = await ProcessRunner.RunAsync("dotnet", argsStr, workingDir, timeoutSeconds);

        if (timedOut)
            return new BuildProjectResult
            {
                Error = $"Build timed out after {timeoutSeconds}s.",
                Command = $"dotnet {argsStr}",
            };

        var combined = stdout + "\n" + stderr;
        var errors   = new List<BuildProjectDiagnostic>();
        var warnings = new List<BuildProjectDiagnostic>();

        foreach (Match m in DiagnosticLine.Matches(combined))
        {
            var entry = new BuildProjectDiagnostic(
                m.Groups["file"].Value.Trim(),
                m.Groups["line"].Success ? int.Parse(m.Groups["line"].Value) : null,
                m.Groups["col"].Success ? int.Parse(m.Groups["col"].Value) : null,
                m.Groups["code"].Value.Trim().ToUpperInvariant(),
                m.Groups["msg"].Value.Trim(),
                m.Groups["proj"].Success ? Path.GetFileNameWithoutExtension(m.Groups["proj"].Value) : null);
            if (m.Groups["severity"].Value.Equals("error", StringComparison.OrdinalIgnoreCase)) errors.Add(entry);
            else warnings.Add(entry);
        }

        // The build already knows file and line; carrying the offending source line (and one of
        // context) removes the build_project → read_file round-trip that only fetched it.
        errors = AttachSourceLines(errors, workingDir);
        warnings = AttachSourceLines(warnings, workingDir);

        var succeeded = exitCode == 0;

        // Automatically run the configured Roslyn analyzers so a build also flags
        // analyzer/code-style issues (not just compiler diagnostics).
        JsonElement? analysis = null;
        if (runAnalyzers)
        {
            try
            {
                var analyzerResult = await _analysis.RunAsync(projectName, "Warning", 200, 120);
                analysis = JsonSerializer.SerializeToElement(analyzerResult, WireOptions);
            }
            catch (Exception ex)
            {
                analysis = JsonSerializer.SerializeToElement(
                    new BuildProjectResult { Error = $"Analyzer pass failed: {ex.Message}" }, WireOptions);
            }
        }

        return new BuildProjectResult
        {
            Succeeded = succeeded,
            ExitCode = exitCode,
            ErrorCount = errors.Count,
            WarningCount = warnings.Count,
            Configuration = configuration,
            NoCopyOutput = noCopyOutput,
            DurationMs = (long)elapsed.TotalMilliseconds,
            Command = $"dotnet {argsStr}",
            Errors = errors,
            Warnings = warnings,
            Analysis = analysis,
            RawOutput = errors.Count == 0 && !succeeded ? ProcessRunner.Truncate(combined) : null,
        };
    }

    /// <summary>
    /// Attach the offending source line and one line of context to every diagnostic whose file and
    /// line exist on disk. Each file is read at most once per build; a diagnostic whose file moved or
    /// vanished keeps its parsed fields and gains nothing.
    /// </summary>
    public static List<BuildProjectDiagnostic> AttachSourceLines(List<BuildProjectDiagnostic> diagnostics, string workingDir)
    {
        if (diagnostics.Count == 0) return diagnostics;

        var cache = new Dictionary<string, string[]?>(StringComparer.OrdinalIgnoreCase);
        var enriched = new List<BuildProjectDiagnostic>(diagnostics.Count);
        foreach (var diagnostic in diagnostics)
        {
            if (diagnostic.Line is not int line || line < 1 || string.IsNullOrWhiteSpace(diagnostic.File))
            {
                enriched.Add(diagnostic);
                continue;
            }

            string path = Path.IsPathRooted(diagnostic.File) ? diagnostic.File : Path.Combine(workingDir, diagnostic.File);
            if (!cache.TryGetValue(path, out var lines))
            {
                try { lines = File.Exists(path) ? File.ReadAllLines(path) : null; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { lines = null; }
                cache[path] = lines;
            }

            if (lines is null || line > lines.Length)
            {
                enriched.Add(diagnostic);
                continue;
            }

            var context = new List<string>(3);
            for (int n = Math.Max(1, line - 1); n <= Math.Min(lines.Length, line + 1); n++)
            {
                context.Add($"{n,5}: {(n == line ? lines[n - 1].Trim() : lines[n - 1].TrimEnd())}");
            }

            enriched.Add(diagnostic with
            {
                SourceLine = lines[line - 1].Trim(),
                SourceContext = context,
            });
        }

        return enriched;
    }

    private static readonly JsonSerializerOptions WireOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
