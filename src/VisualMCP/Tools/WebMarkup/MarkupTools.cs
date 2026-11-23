using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Languages.WebMarkup;

namespace VisualMCP.Tools.WebMarkup;

[McpServerToolType]
public static class MarkupTools
{
    [McpServerTool(Name = "markup_files"), Description(
        "What the solution's HTML and stylesheets are: every .html/.htm and .css/.scss file under the solution (or " +
        "under `path`), with its line, element and id counts (how many ids repeat), the distinct classes a page " +
        "uses / the simple selectors a stylesheet declares, and the findings it carries. " +
        "`kind` picks html, css or both. Build output, node_modules, dist, coverage and vendored libraries are " +
        "skipped. Use it to find the page before reading it; analyze_markup lists the findings. Read-only.")]
    public static Task<MarkupResult> MarkupFiles(
        IMarkupService svc,
        [Description("A file or a directory (default: the solution directory).")] string? path = null,
        [Description("html, css or both (default: both).")] string kind = "both",
        [Description("Maximum files to read (default 500).")] int maxFiles = 500)
        => svc.InventoryAsync(path, kind, maxFiles);

    [McpServerTool(Name = "analyze_markup"), Description(
        "Pattern-based HTML and CSS diagnostics — the static-site half of analyze_razor_pages. HTML rules: " +
        "HTML0001 <img> without alt, HTML0002 <html> without lang, HTML0003 no viewport meta, HTML0004 duplicate " +
        "id, HTML0005 <label> attached to nothing, HTML0006 nested <form>, HTML0007 deprecated element, HTML0008 " +
        "inline event handler, HTML0009 target=_blank without rel, HTML0010 empty href, HTML0011 <button> without " +
        "type, HTML0012 form control without name, HTML0013 subresource over http://, HTML0014 unclosed or " +
        "mismatched tag, HTML0015 a class used in markup that no scanned stylesheet defines, HTML0016 an attribute " +
        "written twice on one element. CSS rules: CSS0001 " +
        "!important, CSS0002 ID selector, CSS0003 empty rule, CSS0004 @import, CSS0005 a selector declared twice, " +
        "CSS0006 unbalanced braces, CSS0007 javascript: URL, CSS0008 expression(), CSS0009 a selector that " +
        "matches no element in the scanned pages, CSS0010 a declaration overridden on every element it matches. " +
        "It reads tags with a quote-aware scanner and both languages with " +
        "comments masked, the CSS rules also run on the content of <style> blocks (a finding there is reported " +
        "on the page's line), and an inline style attribute is checked for !important, a javascript: URL and " +
        "expression(). The selector engine matches a compound part (tag, classes, id, attribute conditions, " +
        ":root/:first-child/:last-child/:only-child/:empty and the :nth-child()/:nth-last-child()/" +
        ":nth-of-type()/:nth-last-of-type() formulas) joined by descendant, child and sibling combinators " +
        "against the page index, with specificity and source order for CSS0010; a dynamic pseudo-class " +
        "(:hover, :checked) and :has() are indexed but never reported, CSS created in JavaScript is outside, " +
        "and it does not render the page. Read-only.")]
    public static Task<MarkupResult> AnalyzeMarkup(
        IMarkupService svc,
        [Description("A file or a directory (default: the solution directory).")] string? path = null,
        [Description("html, css or both (default: both).")] string kind = "both",
        [Description("Minimum severity: info (default), warning or error.")] string minSeverity = "info",
        [Description("Only this rule id, e.g. HTML0001.")] string? rule = null,
        [Description("Maximum files to read (default 500).")] int maxFiles = 500,
        [Description("Maximum findings to return (default 200; the total is always reported).")] int maxFindings = 200)
        => svc.AnalyzeAsync(path, kind, minSeverity, rule, maxFiles, maxFindings);
}
