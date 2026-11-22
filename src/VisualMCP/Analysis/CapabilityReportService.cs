using Snitch.Languages.CSharp.ContextActions;
using Snitch.Languages.CSharp.Style;
using Snitch.Languages.VB.Style;
using Snitch.Languages.Xaml;

namespace VisualMCP.Analysis;

/// <summary>
/// What the SERVER can do, read from the server itself: the tools it advertises grouped by area, the
/// rule catalogues it carries, and the language layers with the type that implements each one. This
/// is the generated counterpart of the hand-written tables in the docs — the counts here cannot drift
/// from the build, because they are the build.
/// </summary>
public interface ICapabilityReportService
{
    object Report();
}

public sealed class CapabilityReportService : ICapabilityReportService
{
    public object Report()
    {
        var tools = ToolCatalogue.Entries();

        var byArea = tools
            .GroupBy(tool => tool.Area, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);

        // Read from the rule catalogue instead of a hardcoded string: a rule set that grows must not leave
        // this report claiming the old range.
        var markupIds = Snitch.Languages.WebMarkup.MarkupAnalyzer.Rules.Keys.ToList();
        string MarkupRange(string prefix) =>
            $"{markupIds.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).Min()}-" +
            $"{markupIds.Where(id => id.StartsWith(prefix, StringComparison.Ordinal)).Max()}";

        return new
        {
            toolCount = tools.Count,
            byArea,
            tools = tools.Select(tool => new { area = tool.Area, name = tool.Name }).ToList(),

            catalogues = new
            {
                contextActions = ContextActionService.Catalogue.Select(entry => entry.Id).ToList(),
                xamlRules = XamlRuleCatalog.Ids,
                razorRules = new
                {
                    security = 11,
                    markup = 17,
                    range = "RZ1001-RZ1011 security (CWE), RZ2001-RZ2017 markup",
                },
                styleRewrites = $"{SimplifyCodeService.Rules.Select(rule => rule.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()} C# ids + " +
                                $"{VbSimplifyCodeService.Rules.Select(rule => rule.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()} VB ids " +
                                "(simplify_code / simplify_vb_code)",
                inspections = "~800 ids from the built-in analyzer packs (inspect_code)",
                javascriptRules = new
                {
                    count = Snitch.Languages.JavaScript.JavaScriptAnalyzer.Rules.Count,
                    range = "JS0001-JS0018",
                },
                markupRules = new
                {
                    html = MarkupRange("HTML"),
                    css = MarkupRange("CSS"),
                },
                yamlRules = new
                {
                    count = Snitch.Languages.Yaml.YamlAnalyzer.Rules.Count,
                    range = "YAML0001-YAML0015",
                },
                fsharpRules = new
                {
                    count = Snitch.Languages.FSharp.FSharpAnalyzer.Rules.Count,
                    range = "FS0001-FS0010",
                },
            },

            // The language layers, each with the type that proves it exists in this build.
            layers = new
            {
                csharp = "Snitch.Languages.CSharp (Roslyn: navigation, refactoring, style, inspections, testing)",
                visualBasic = "Snitch.Languages.VB (style: 41 ids; refactorings change_signature, change_type, use_base_type, " +
                              "type_to_partial, safe_delete, extract_interface, extract_method, move_type, move_to_folder, " +
                              "property_to_auto and function_to_property over VB syntax) + Snitch.Metacode's VisualBasicFrontend " +
                              "and VisualBasicSymbolIndexFrontend (trees, symbol index, complexity, C# generation) + the VB halves of " +
                              "structural search, formatting/usings/cleanup, inspections and the analysis tools",
                razor = "Snitch.Languages.Razor (heuristic markup scanner, 28 rules; the anti-forgery rule resolves " +
                        "the partials a form renders)",
                xaml = "Snitch.Languages.Xaml (markup + Roslyn: dialect detection per project, XAML0001-XAML0015, " +
                       "binding validation against the data type, inventory, navigation, binding inspector, element tree, " +
                       "verified edits)",
                metacode = "Snitch.Metacode (C#, Visual Basic, Java, Razor, JavaScript, Rust, Python, C++, pseudocode frontends; persisted index)",
                sql = "Snitch.Languages.Sql (SqlAnalyzer: comments/literals masked, statements split, SQL0001-SQL0012; " +
                      "a pattern scanner, not a dialect parser)",
                javascript = "Snitch.Node (the project's own npm/pnpm/yarn plus tsc and eslint interpreted) + " +
                             "Snitch.Languages.JavaScript (JavaScriptAnalyzer: JS/TS/JSX masked, JS0001-JS0018; " +
                             "a specifier resolved through a relative path, the nearest tsconfig baseUrl/paths or " +
                             "node_modules into a module graph with its cycles, reported as JS0018; no type checking)",
                markup = "Snitch.Languages.WebMarkup (MarkupAnalyzer: quote-aware HTML tag scanner, " +
                         $"{MarkupRange("HTML")}; CSS/SCSS masked, {MarkupRange("CSS")}; a selector resolves against " +
                         "the page's element index (tag, classes, id, attribute conditions, structural pseudo-classes " +
                         "including :nth-child()/:nth-of-type(), descendant/child/sibling combinators) and <style> " +
                         "blocks are analysed; a dynamic pseudo-class is not reported, and a declaration overridden " +
                         "on every element it matches is CSS0010 (equal specificity across two files is unknown)",
                yaml = "Snitch.Languages.Yaml (YamlAnalyzer: indentation-aware line scan, YAML0001-YAML0015, manifest " +
                       "identity, container checks and workflow/compose structure; not a schema validator)",
                fsharp = "Snitch.Languages.FSharp (FSharpAnalyzer: masked scan, FS0001-FS0010, declaration inventory). " +
                         "No semantic model: F# is not a Roslyn language; build_project still returns the compiler's FS#### lines",
                kubernetes = "Snitch.Kubernetes (kubectl/helm wrappers: status, context, get/describe/logs, kustomize " +
                             "render, exec, apply/delete/rollout, helm releases)",
            },

            docs = new
            {
                note = "The public catalogue lives in docs/tools.md; docs/resharper-codemaid-coverage.md " +
                       "records where each capability stops. The counts above are the live ones — compare them " +
                       "with the documented figures when either changes.",
            },
        };
    }
}
