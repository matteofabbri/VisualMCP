using Microsoft.CodeAnalysis;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Analysis;

public interface IAnalyzeDependenciesService
{
    Task<AnalysisReportResult> AnalyzeDependencies();
}

public sealed class AnalyzeDependenciesService : IAnalyzeDependenciesService
{
    private readonly IRoslynWorkspace _workspace;
    public AnalyzeDependenciesService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<AnalysisReportResult> AnalyzeDependencies()
    {
        var solution = await _workspace.EnsureSolutionLoadedAsync();
        if (solution is null)
            return new DependenciesReportResult
            {
                Error = "No C# solution could be auto-located from the working directory. Provide an explicit path to the .sln/.slnx.",
            };

        var idToName = solution.Projects.ToDictionary(p => p.Id, p => p.Name);

        // Build adjacency list
        var edges = solution.Projects
            .SelectMany(p => p.ProjectReferences.Select(r => (From: p.Name, To: idToName.GetValueOrDefault(r.ProjectId, r.ProjectId.ToString()))))
            .ToList();

        var projectNodes = solution.Projects.Select(p => new DependencyProjectRow(
            p.Name,
            p.ProjectReferences.Select(r => idToName.GetValueOrDefault(r.ProjectId, r.ProjectId.ToString())).ToList(),
            edges.Where(e => e.To == p.Name).Select(e => e.From).ToList())).ToList();

        // Detect cycles via DFS
        var cycles = FindCycles(solution.Projects.Select(p => p.Name).ToList(), edges);

        // Find projects that are referenced but whose types are not actually used
        // (heuristic: no ProjectReference in Roslyn model means no type cross-usage)
        // � Roslyn doesn't expose unused-ref detection at the project level directly,
        // so we flag projects with zero in-edges (potential leaf orphans) separately.
        var referencedProjects = new HashSet<string>(edges.Select(e => e.To));
        var rootProjects = solution.Projects
            .Where(p => !referencedProjects.Contains(p.Name))
            .Select(p => p.Name)
            .ToList();

        return new DependenciesReportResult
        {
            ProjectCount = solution.ProjectIds.Count,
            EdgeCount = edges.Count,
            RootProjects = rootProjects,   // projects nothing depends on
            Cycles = cycles.Count == 0 ? null : cycles,
            HasCycles = cycles.Count > 0,
            Projects = projectNodes,
        };
    }

    private static List<List<string>> FindCycles(List<string> nodes, List<(string From, string To)> edges)
    {
        var adj = nodes.ToDictionary(n => n, _ => new List<string>());
        foreach (var (from, to) in edges)
            if (adj.ContainsKey(from) && adj.ContainsKey(to))
                adj[from].Add(to);

        var visited  = new HashSet<string>();
        var inStack  = new HashSet<string>();
        var cycles   = new List<List<string>>();
        var stack    = new List<string>();

        void Dfs(string node)
        {
            visited.Add(node);
            inStack.Add(node);
            stack.Add(node);

            foreach (var neighbour in adj[node])
            {
                if (!visited.Contains(neighbour))
                    Dfs(neighbour);
                else if (inStack.Contains(neighbour))
                {
                    // Extract cycle
                    var idx = stack.IndexOf(neighbour);
                    cycles.Add(stack[idx..].Concat([neighbour]).ToList());
                }
            }

            stack.RemoveAt(stack.Count - 1);
            inStack.Remove(node);
        }

        foreach (var node in nodes)
            if (!visited.Contains(node))
                Dfs(node);

        return cycles;
    }
}
