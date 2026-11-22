using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Metacode.Coding;

namespace VisualMCP.Tools.Metacode;

[McpServerToolType]
public static class MetacodingTool
{
    [McpServerTool(Name = "metacoding"), Description(
        "Write code through the METACODE model — the operations that are more than a mechanical style rule. The trivial " +
        "improvements stay where they are (simplify_code for style quick-fixes, the Refactoring tools for rename/extract/" +
        "change-signature, code_cleanup for a whole-file sweep); use THIS for the two that end in a metacode tree:\n" +
        "• action=rewrite — replace the code of an existing declaration with what 'source' describes, emit it as C#, and " +
        "write it back to the file the declaration came from. The model keeps its own AST and produces source only where " +
        "an emitter exists — C# today — so the edit must land in a .cs file: a declaration read from a page, a .vb file or " +
        "a JavaScript module is refused, because writing C# into it would produce a file its own compiler rejects. " +
        "'source' is metacode pseudocode by default (language=pseudo) or C# (language=cs). Previewed unless dryRun=false; " +
        "every write is compiler-gated (refused when it would add an error) and refreshes the stored tree.\n" +
        "• action=insert — append a NEW member, generated the same way, to an existing type. Same gate and preview.\n" +
        "A rewrite/insert answers with the generated C#, the line diff and the compiler verdict. Decompiling a binary is " +
        "not this tool's job: REA, the server the visualmcp skill depends on, owns binary and .NET decompilation.")]
    public static async Task<object> Metacoding(
        IMetacodeCodingService coding,
        [Description("rewrite | insert.")] string action,
        [Description("rewrite: the declaration to replace — a name ('Divide'), a qualified name ('Calculator.Divide') or a declaration key.")]
        string? symbol = null,
        [Description("insert: the type to add the member to — simple ('Calculator') or qualified ('Demo.Calculator').")]
        string? intoType = null,
        [Description("rewrite/insert: the new code. Canonical pseudocode by default, or C# when language=cs.")] string? source = null,
        [Description("rewrite/insert: 'pseudo' (default) or 'cs'.")] string? language = null,
        [Description("rewrite/insert: preview only (default true). Pass false to write the file.")] bool dryRun = true,
        CancellationToken cancellationToken = default)
    {
        switch ((action ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "rewrite":
                if (string.IsNullOrWhiteSpace(symbol))
                    return new { error = "rewrite needs symbol (the declaration to replace) and source." };

                return await coding.RewriteAsync(symbol!, source ?? string.Empty, language, dryRun, cancellationToken);

            case "insert":
                if (string.IsNullOrWhiteSpace(intoType))
                    return new { error = "insert needs intoType (the type to extend) and source." };

                return await coding.InsertAsync(intoType!, source ?? string.Empty, language, dryRun, cancellationToken);

            default:
                return new { error = "action must be rewrite or insert." };
        }
    }
}
