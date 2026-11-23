using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Analysis;

/// <summary>
/// The namespace-level dependency edges of the solution, collected the way an architecture rule needs
/// them: the declaring type's namespace on one side, the type its code actually touches on the other.
/// </summary>
internal static class NamespaceEdges
{
    public sealed record Edge(string From, string To, string File, int Line);

    public static async Task<List<Edge>> CollectAsync(
        Solution solution, string? namespaceFilter, CancellationToken cancellationToken)
    {
        var edges = new List<Edge>();

        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents.Where(d => d.SourceCodeKind == SourceCodeKind.Regular))
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var model = await document.GetSemanticModelAsync(cancellationToken);
                if (root is null || model is null) continue;

                foreach (var declaration in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol symbol) continue;

                    var source = symbol.ContainingNamespace?.ToDisplayString() ?? "<global>";
                    if (namespaceFilter is not null && !source.Contains(namespaceFilter, StringComparison.OrdinalIgnoreCase))
                        continue;

                    foreach (var identifier in declaration.DescendantNodes().OfType<IdentifierNameSyntax>())
                    {
                        var info = model.GetSymbolInfo(identifier, cancellationToken).Symbol;
                        var target = info as INamedTypeSymbol ?? info?.ContainingType;
                        if (target is null) continue;

                        var targetNamespace = target.ContainingNamespace?.ToDisplayString() ?? "<global>";
                        if (targetNamespace is "<global>" || targetNamespace == source) continue;
                        if (namespaceFilter is not null &&
                            !targetNamespace.Contains(namespaceFilter, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var position = identifier.GetLocation().GetLineSpan().StartLinePosition;
                        edges.Add(new Edge(source, targetNamespace, document.FilePath ?? document.Name, position.Line + 1));
                    }
                }
            }
        }

        return edges;
    }
}

/// <summary>
/// Layer enforcement: the caller names the layers top-to-bottom (Web, Application, Domain,
/// Infrastructure); a dependency may only point downwards. Every edge that points back up is a
/// violation with a file and line to look at — the check ReSharper's architecture rules do, over the
/// real type usages instead of the project references.
/// </summary>
public interface ICheckLayerViolationsService
{
    Task<object> Check(string layers, string? namespaceFilter, int maxResults, CancellationToken cancellationToken = default);
}

public sealed class CheckLayerViolationsService : ICheckLayerViolationsService
{
    private readonly IRoslynWorkspace _workspace;

    public CheckLayerViolationsService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<object> Check(
        string layers, string? namespaceFilter, int maxResults, CancellationToken cancellationToken = default)
    {
        var ordered = (layers ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (ordered.Count < 2)
            return new { error = "layers must list at least two layer names, top-most first (e.g. 'Web,Application,Domain,Infrastructure')." };

        var solution = await _workspace.EnsureSolutionLoadedAsync(cancellationToken);
        if (solution is null)
            return new { error = "No C# solution could be auto-located from the working directory. Call load_solution first." };

        var edges = await NamespaceEdges.CollectAsync(solution, namespaceFilter, cancellationToken);

        var violations = new List<object>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var edge in edges)
        {
            var from = LayerOf(edge.From, ordered);
            var to = LayerOf(edge.To, ordered);
            if (from is null || to is null) continue;

            var fromRank = ordered.IndexOf(from);
            var toRank = ordered.IndexOf(to);

            // Same layer is allowed; a dependency may only go downwards (to a higher index).
            if (toRank >= fromRank) continue;

            var key = from + ">" + to + "|" + edge.From + "|" + edge.To;
            if (!seen.Add(key)) continue;

            violations.Add(new
            {
                from,
                to,
                fromNamespace = edge.From,
                toNamespace = edge.To,
                @file = edge.File,
                line = edge.Line,
                rule = $"'{from}' must not depend on '{to}' (that dependency points up).",
            });

            if (violations.Count >= (maxResults <= 0 ? 200 : maxResults)) break;
        }

        return new
        {
            tool = "check_layer_violations",
            layers = ordered,
            edgesConsidered = edges.Count,
            violationCount = violations.Count,
            clean = violations.Count == 0,
            violations,
            note = violations.Count == 0
                ? "Every mapped dependency between these layers points downwards."
                : "Each entry is a place where the code reaches back up a layer.",
        };
    }

    /// <summary>
    /// Which layer a namespace belongs to: the longest layer name that appears as a namespace segment,
    /// so `Web` and `WebApi` resolve correctly when both are listed.
    /// </summary>
    internal static string? LayerOf(string @namespace, IReadOnlyList<string> layers)
    {
        var segments = @namespace.Split('.');

        return layers
            .Where(layer => segments.Any(segment => string.Equals(segment, layer, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(layer => layer.Length)
            .FirstOrDefault();
    }
}

/// <summary>
/// Exports the dependency graph in a shape a diagram tool understands — Graphviz DOT or Mermaid — at
/// project, namespace or type level. `analyze_dependencies` answers the question in JSON; this produces
/// the artifact you paste into a document.
/// </summary>
public interface IExportDependencyGraphService
{
    Task<DependencyGraphResult> Export(string format, string level, CancellationToken cancellationToken = default);
}

public sealed class ExportDependencyGraphService : IExportDependencyGraphService
{
    /// <summary>Upper bound on type nodes: a diagram with more is unreadable, and the answer says so.</summary>
    private const int MaxTypeNodes = 300;

    private readonly IRoslynWorkspace _workspace;

    public ExportDependencyGraphService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<DependencyGraphResult> Export(string format, string level, CancellationToken cancellationToken = default)
    {
        var kind = (format ?? "dot").Trim().ToLowerInvariant();
        if (kind is not ("dot" or "mermaid"))
            return new DependencyGraphResult { Error = "format must be dot or mermaid." };

        var scope = (level ?? "projects").Trim().ToLowerInvariant();
        if (scope is not ("projects" or "namespaces" or "types"))
            return new DependencyGraphResult { Error = "level must be projects, namespaces or types." };

        var solution = await _workspace.EnsureSolutionLoadedAsync(cancellationToken);
        if (solution is null)
            return new DependencyGraphResult
            {
                Error = "No C# solution could be auto-located from the working directory. Call load_solution first.",
            };

        var edges = new List<(string From, string To)>();
        var truncated = false;
        var totalNodes = 0;

        switch (scope)
        {
            case "projects":
            {
                var names = solution.Projects.ToDictionary(project => project.Id, project => project.Name);
                edges.AddRange(solution.Projects
                    .SelectMany(project => project.ProjectReferences
                        .Where(reference => names.ContainsKey(reference.ProjectId))
                        .Select(reference => (From: names[project.Id], To: names[reference.ProjectId]))));
                break;
            }

            case "namespaces":
            {
                var collected = await NamespaceEdges.CollectAsync(solution, null, cancellationToken);
                edges.AddRange(collected.Select(edge => (edge.From, edge.To)).Distinct());
                break;
            }

            default:
            {
                var collected = await TypeEdgesAsync(solution, cancellationToken);
                totalNodes = collected.Nodes;
                edges.AddRange(collected.Edges);
                break;
            }
        }

        var allNodes = edges.SelectMany(edge => new[] { edge.From, edge.To }).Distinct(StringComparer.Ordinal).OrderBy(name => name).ToList();
        if (allNodes.Count > MaxTypeNodes)
        {
            // Keep the most connected types: a graph cut at 300 nodes has to be the interesting 300.
            var degree = allNodes.ToDictionary(name => name, _ => 0, StringComparer.Ordinal);
            foreach (var (from, to) in edges)
            {
                degree[from]++;
                degree[to]++;
            }

            var kept = allNodes.OrderByDescending(name => degree[name]).ThenBy(name => name, StringComparer.Ordinal)
                .Take(MaxTypeNodes).ToHashSet(StringComparer.Ordinal);
            edges = edges.Where(edge => kept.Contains(edge.From) && kept.Contains(edge.To)).ToList();
            allNodes = kept.OrderBy(name => name, StringComparer.Ordinal).ToList();
            truncated = true;
        }

        var nodes = allNodes;
        var graph = kind == "dot" ? Dot(nodes, edges) : Mermaid(nodes, edges);

        return new DependencyGraphResult
        {
            Tool = "export_dependency_graph",
            Format = kind,
            Level = scope,
            NodeCount = nodes.Count,
            EdgeCount = edges.Distinct().Count(),
            TypeNodesFound = totalNodes > 0 ? totalNodes : (int?)null,
            Truncated = truncated,
            Graph = graph,
        };
    }

    /// <summary>
    /// The type-level edges: for each type declared in source, the types its own code names — fields,
    /// parameters, returns, casts, creations and generic arguments all land in one edge set, deduplicated.
    /// </summary>
    private static async Task<(List<(string From, string To)> Edges, int Nodes)> TypeEdgesAsync(
        Solution solution, CancellationToken cancellationToken)
    {
        var edges = new List<(string From, string To)>();
        var nodes = new HashSet<string>(StringComparer.Ordinal);

        foreach (var project in solution.Projects)
        {
            foreach (var document in project.Documents.Where(document => document.SourceCodeKind == SourceCodeKind.Regular))
            {
                var root = await document.GetSyntaxRootAsync(cancellationToken);
                var model = await document.GetSemanticModelAsync(cancellationToken);
                if (root is null || model is null) continue;

                foreach (var declaration in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
                {
                    if (model.GetDeclaredSymbol(declaration, cancellationToken) is not INamedTypeSymbol source) continue;
                    var from = Display(source);
                    nodes.Add(from);

                    foreach (var name in declaration.DescendantNodes().OfType<SimpleNameSyntax>())
                    {
                        if (model.GetSymbolInfo(name, cancellationToken).Symbol is not INamedTypeSymbol target) continue;
                        if (target.TypeKind is TypeKind.Error) continue;
                        // Only types the solution declares: a metadata type is a dependency, not a node.
                        if (target.DeclaringSyntaxReferences.Length == 0) continue;
                        if (SymbolEqualityComparer.Default.Equals(target, source)) continue;

                        var to = Display(target);
                        if (to == from) continue;

                        nodes.Add(to);
                        edges.Add((from, to));
                    }
                }
            }
        }

        return (edges.Distinct().ToList(), nodes.Count);
    }

    private static string Display(INamedTypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);

    private static string Dot(IReadOnlyList<string> nodes, IReadOnlyList<(string From, string To)> edges)
    {
        var builder = new StringBuilder();
        builder.AppendLine("digraph dependencies {");
        builder.AppendLine("  rankdir=LR;");
        builder.AppendLine("  node [shape=box, fontname=\"Segoe UI\"];");
        foreach (var node in nodes) builder.Append("  \"").Append(Escape(node)).AppendLine("\";");
        foreach (var edge in edges.Distinct())
            builder.Append("  \"").Append(Escape(edge.From)).Append("\" -> \"").Append(Escape(edge.To)).AppendLine("\";");
        builder.Append('}');
        return builder.ToString();
    }

    private static string Mermaid(IReadOnlyList<string> nodes, IReadOnlyList<(string From, string To)> edges)
    {
        var builder = new StringBuilder();
        builder.AppendLine("graph LR");
        foreach (var node in nodes)
            builder.Append("  ").Append(Id(node)).Append("[\"").Append(Escape(node)).AppendLine("\"]");
        foreach (var edge in edges.Distinct())
            builder.Append("  ").Append(Id(edge.From)).Append(" --> ").AppendLine(Id(edge.To));
        return builder.ToString().TrimEnd();
    }

    private static string Id(string name) =>
        new string(name.Select(character => char.IsLetterOrDigit(character) ? character : '_').ToArray());

    private static string Escape(string name) => name.Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal);
}
