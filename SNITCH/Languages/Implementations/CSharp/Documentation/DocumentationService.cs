using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using System.Xml.Linq;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Documentation;

public interface IDocumentationService
{
    Task<DocumentationResult> GetXmlDocsAsync(string symbolName, string? containingType);
    Task<DocumentationResult> FindUndocumentedAsync(string? projectName, bool includeProtected);
    Task<DocumentationResult> ReadProjectDocsAsync(bool includeContent, string? nameFilter, int maxChars);
}

public sealed class DocumentationService : IDocumentationService
{
    private readonly SnitchContext _context;
    public DocumentationService(SnitchContext context) => _context = context;

    // ── get_xml_docs ──────────────────────────────────────────────────────────
    public async Task<DocumentationResult> GetXmlDocsAsync(string symbolName, string? containingType)
    {
        var solution = (await _context.EnsureOpenedAsync())?.Loaded;
        if (solution is null)
            return new DocumentationFailure
            {
                Error = "No C# solution could be auto-located from the working directory. Provide an explicit path to the .sln/.slnx.",
            };

        var candidates = await SymbolFinder.FindSourceDeclarationsAsync(
            solution, name => name.Equals(symbolName, StringComparison.OrdinalIgnoreCase), SymbolFilter.All);

        var symbols = candidates
            .Where(s => containingType is null || (s.ContainingType?.Name.Equals(containingType, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        if (symbols.Count == 0)
            return new DocumentationFailure { Error = $"Symbol '{symbolName}' not found." };

        var results = symbols.Select(sym =>
        {
            var raw = sym.GetDocumentationCommentXml()?.Trim();
            if (string.IsNullOrEmpty(raw))
                return new XmlDocSymbolRow(sym.ToDisplayString(), sym.Kind.ToString(), false, null, null);

            return new XmlDocSymbolRow(
                sym.ToDisplayString(), sym.Kind.ToString(), true, raw, ParseXmlDoc(raw));
        }).ToList();

        return new GetXmlDocsResult
        {
            SymbolName = symbolName,
            MatchCount = results.Count,
            Results = results,
        };
    }

    private static XmlDocParsed ParseXmlDoc(string xml)
    {
        try
        {
            var doc = XDocument.Parse($"<root>{xml}</root>");
            var root = doc.Root!;
            return new XmlDocParsed
            {
                Summary = InnerText(root.Element("summary")),
                Returns = InnerText(root.Element("returns")),
                Remarks = InnerText(root.Element("remarks")),
                Params = root.Elements("param")
                    .Select(e => new XmlDocParam(e.Attribute("name")?.Value, e.Value.Trim()))
                    .ToList(),
                TypeParams = root.Elements("typeparam")
                    .Select(e => new XmlDocParam(e.Attribute("name")?.Value, e.Value.Trim()))
                    .ToList(),
                Exceptions = root.Elements("exception")
                    .Select(e => new XmlDocException(e.Attribute("cref")?.Value, e.Value.Trim()))
                    .ToList(),
                SeeAlso = root.Elements("seealso").Select(e => e.Attribute("cref")?.Value).ToList(),
            };
        }
        catch { return new XmlDocParsed { Raw = xml }; }
    }

    private static string? InnerText(XElement? el) =>
        el is null ? null : el.Value.Trim() is { Length: > 0 } t ? t : null;

    // ── find_undocumented_public_api ──────────────────────────────────────────
    public async Task<DocumentationResult> FindUndocumentedAsync(string? projectName, bool includeProtected)
    {
        var solution = (await _context.EnsureOpenedAsync())?.Loaded;
        if (solution is null)
            return new DocumentationFailure
            {
                Error = "No C# solution could be auto-located from the working directory. Provide an explicit path to the .sln/.slnx.",
            };

        var projects = solution.Projects.Where(p => projectName is null || p.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (projectName is not null && projects.Count == 0)
            return new DocumentationFailure { Error = $"Project '{projectName}' not found." };

        var undocumented = new List<UndocumentedSymbolRow>();

        foreach (var project in projects)
            foreach (var document in project.Documents.Where(d => d.SourceCodeKind == SourceCodeKind.Regular))
            {
                var root  = await document.GetSyntaxRootAsync();
                var model = await document.GetSemanticModelAsync();
                if (root is null || model is null) continue;

                foreach (var node in root.DescendantNodes())
                {
                    var sym = model.GetDeclaredSymbol(node);
                    if (sym is null || sym.IsImplicitlyDeclared) continue;

                    var access = sym.DeclaredAccessibility;
                    bool isPublic    = access == Accessibility.Public;
                    bool isProtected = access is Accessibility.Protected or Accessibility.ProtectedOrInternal;
                    if (!isPublic && !(includeProtected && isProtected)) continue;

                    if (sym is IMethodSymbol m && m.MethodKind is
                        MethodKind.PropertyGet or MethodKind.PropertySet or
                        MethodKind.EventAdd or MethodKind.EventRemove or MethodKind.Destructor) continue;

                    var doc = sym.GetDocumentationCommentXml()?.Trim();
                    if (string.IsNullOrEmpty(doc))
                    {
                        var loc = sym.Locations.FirstOrDefault(l => l.IsInSource);
                        undocumented.Add(new UndocumentedSymbolRow(
                            sym.ToDisplayString(),
                            sym.Kind.ToString(),
                            access.ToString(),
                            project.Name,
                            loc?.SourceTree?.FilePath,
                            loc?.GetLineSpan().StartLinePosition.Line + 1));
                    }
                }
            }

        var byKind = undocumented
            .GroupBy(s => s.Kind)
            .ToDictionary(g => g.Key, g => g.Count());
        return new FindUndocumentedResult
        {
            ProjectFilter = projectName ?? "all",
            IncludeProtected = includeProtected,
            UndocumentedCount = undocumented.Count,
            ByKind = byKind,
            Undocumented = undocumented,
        };
    }

    // ── read_project_docs ─────────────────────────────────────────────────────
    public async Task<DocumentationResult> ReadProjectDocsAsync(bool includeContent, string? nameFilter, int maxChars)
    {
        await _context.EnsureOpenedAsync();

        var docs = _context.Docs;
        var root = _context.WorkingDirectory;

        var filtered = docs.Where(d => nameFilter is null || d.RelativePath.Contains(nameFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        var budget = Math.Clamp(maxChars, 1000, 400_000);
        var truncatedForBudget = false;

        var files = filtered.Select(d =>
        {
            string? content = null;
            if (includeContent && d.Content is not null)
            {
                if (budget <= 0) truncatedForBudget = true;
                else if (d.Content.Length > budget) { content = d.Content[..budget] + "\n…(truncated — content budget reached)"; budget = 0; truncatedForBudget = true; }
                else { content = d.Content; budget -= d.Content.Length; }
            }
            return new ProjectDocRow(d.RelativePath, d.SizeBytes, d.ContentOmitted, content);
        }).ToList();

        return new ReadProjectDocsResult
        {
            Root = root,
            FileCount = filtered.Count,
            TotalDocFiles = docs.Count,
            ContentBudgetExhausted = truncatedForBudget,
            Files = files,
        };
    }
}
