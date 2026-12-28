using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Snitch.Search;

/// <summary>
/// The top-level outline of a file for <c>search_text detail="file"</c>: the types a C# or Visual
/// Basic file declares (kind, name, line) or the headings of a Markdown page. It parses the text
/// without the loaded solution, so a file outside the workspace gets the same answer as one inside it.
/// </summary>
public static class FileOutline
{
    private static readonly Regex MarkdownHeading = new(
        @"^\s{0,3}#{1,6}\s+(?<text>.+?)\s*#*\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex VisualBasicType = new(
        @"^\s*(?:Public\s+|Friend\s+|Protected\s+|Private\s+|Partial\s+|MustInherit\s+|NotInheritable\s+)*" +
        @"(?<kind>Class|Module|Interface|Structure|Enum)\s+(?<name>[A-Za-z_]\w*)",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>
    /// One entry per top-level declaration, e.g. <c>class Manuscript (line 12)</c> or
    /// <c># Overview (line 1)</c>; at most <paramref name="max"/> entries, empty when the file has no outline.
    /// </summary>
    public static IReadOnlyList<string> Lines(string path, int max = 20)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return [];
            var info = new FileInfo(path);
            if (info.Length > 512 * 1024) return [];

            return info.Extension.ToLowerInvariant() switch
            {
                ".cs" => FromCSharp(File.ReadAllText(path), max),
                ".vb" => FromVisualBasic(File.ReadAllText(path), max),
                ".md" or ".markdown" => FromMarkdown(File.ReadAllText(path), max),
                _ => [],
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    private static List<string> FromCSharp(string text, int max)
    {
        var lines = new List<string>();
        var root = CSharpSyntaxTree.ParseText(text, path: "", options: new CSharpParseOptions(kind: SourceCodeKind.Regular)).GetRoot();

        void Collect(SyntaxList<MemberDeclarationSyntax> members)
        {
            foreach (var member in members)
            {
                if (lines.Count >= max) return;

                if (member is BaseNamespaceDeclarationSyntax ns)
                {
                    Collect(ns.Members);
                    continue;
                }

                string? kind = member switch
                {
                    ClassDeclarationSyntax => "class",
                    StructDeclarationSyntax => "struct",
                    InterfaceDeclarationSyntax => "interface",
                    EnumDeclarationSyntax => "enum",
                    RecordDeclarationSyntax record =>
                        record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "record struct" : "record",
                    DelegateDeclarationSyntax => "delegate",
                    _ => null,
                };
                if (kind is null) continue;

                string name = member switch
                {
                    TypeDeclarationSyntax type => type.Identifier.Text + type.TypeParameterList?.ToString(),
                    EnumDeclarationSyntax enumeration => enumeration.Identifier.Text,
                    DelegateDeclarationSyntax del => del.Identifier.Text + del.TypeParameterList?.ToString(),
                    _ => member.ToString(),
                };
                int line = member.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                lines.Add($"{kind} {name} (line {line})");
            }
        }

        Collect(root is CompilationUnitSyntax unit ? unit.Members : default);
        return lines;
    }

    private static List<string> FromVisualBasic(string text, int max)
    {
        var lines = new List<string>();
        foreach (Match match in VisualBasicType.Matches(text))
        {
            if (lines.Count >= max) break;
            int line = text.Take(match.Index).Count(c => c == '\n') + 1;
            lines.Add($"{match.Groups["kind"].Value.ToLowerInvariant()} {match.Groups["name"].Value} (line {line})");
        }

        return lines;
    }

    private static List<string> FromMarkdown(string text, int max)
    {
        var lines = new List<string>();
        int lineNumber = 1;
        int cursor = 0;
        foreach (Match match in MarkdownHeading.Matches(text))
        {
            if (lines.Count >= max) break;
            lineNumber += text.AsSpan(cursor, match.Index - cursor).Count('\n');
            cursor = match.Index;
            lines.Add($"{match.Groups["text"].Value.Trim()} (line {lineNumber})");
        }

        return lines;
    }
}
