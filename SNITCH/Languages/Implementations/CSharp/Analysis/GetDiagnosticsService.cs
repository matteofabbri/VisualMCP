using Microsoft.CodeAnalysis;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Analysis;

public interface IGetDiagnosticsService
{
    Task<AnalysisReportResult> GetDiagnostics(string? projectName, string minSeverity);
}

public sealed class GetDiagnosticsService : IGetDiagnosticsService
{
    private readonly IRoslynWorkspace _workspace;
    public GetDiagnosticsService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<AnalysisReportResult> GetDiagnostics(
        string? projectName = null,
        string minSeverity = "Warning")
    {
        var solution = await _workspace.EnsureSolutionLoadedAsync();
        if (solution is null)
            return new DiagnosticsReportResult
            {
                Error = "No C# solution could be auto-located from the working directory. Provide an explicit path to the .sln/.slnx.",
            };

        var threshold = minSeverity.ToLowerInvariant() switch
        {
            "hidden"  => DiagnosticSeverity.Hidden,
            "info"    => DiagnosticSeverity.Info,
            "warning" => DiagnosticSeverity.Warning,
            "error"   => DiagnosticSeverity.Error,
            _         => DiagnosticSeverity.Warning,
        };

        var projects = solution.Projects
            .Where(p => projectName is null || p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (projectName is not null && projects.Count == 0)
            return new DiagnosticsReportResult { Error = $"Project '{projectName}' not found." };

        var allDiagnostics = new List<DiagnosticRow>();

        foreach (var project in projects)
        {
            var compilation = await project.GetCompilationAsync();
            if (compilation is null) continue;

            var diags = compilation.GetDiagnostics()
                .Where(d => d.Severity >= threshold && !d.IsSuppressed)
                .Select(d =>
                {
                    var loc = d.Location.IsInSource ? d.Location.GetLineSpan() : default;
                    return new DiagnosticRow(
                        project.Name,
                        d.Severity.ToString(),
                        d.Id,
                        d.GetMessage(),
                        d.Location.IsInSource ? loc.Path : null,
                        d.Location.IsInSource ? loc.StartLinePosition.Line + 1 : null,
                        d.Location.IsInSource ? loc.StartLinePosition.Character + 1 : null);
                })
                .OrderBy(d => d.Severity == "Error" ? 0 : d.Severity == "Warning" ? 1 : 2)
                .ThenBy(d => d.FilePath)
                .ThenBy(d => d.Line)
                .ToList();

            allDiagnostics.AddRange(diags);
        }

        var errors = allDiagnostics.Count(d => d.Severity == "Error");
        var warnings = allDiagnostics.Count(d => d.Severity == "Warning");

        return new DiagnosticsReportResult
        {
            ProjectFilter = projectName ?? "all",
            MinSeverity = minSeverity,
            Summary = new DiagnosticsSummary(errors, warnings, allDiagnostics.Count),
            Diagnostics = allDiagnostics,
        };
    }
}
