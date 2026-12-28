using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Snitch.IO;

/// <summary>
/// One-line descriptions of files for <c>read_tree summary=true</c>: the first XML doc summary or
/// the type a source file declares, the first heading of a Markdown page. A file with no synopsis
/// returns null, so the tree keeps its bare name and size.
/// </summary>
public static class FileSynopsis
{
    private const int MaxLength = 110;
    private const long MaxFileBytes = 512 * 1024;

    private static readonly Regex SummaryTag = new(
        @"<summary>\s*(?<text>.*?)\s*</summary>",
        RegexOptions.Compiled | RegexOptions.Singleline);

    private static readonly Regex Tag = new(@"<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex LineCommentPrefix = new(@"^\s*(?:///|<!--|''')\s?", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex MarkdownHeading = new(@"^\s{0,3}#{1,6}\s+(?<text>.+?)\s*#*\s*$", RegexOptions.Compiled | RegexOptions.Multiline);
    private static readonly Regex VisualBasicType = new(
        @"^\s*(?:Public\s+|Friend\s+|Protected\s+|Private\s+|Partial\s+|MustInherit\s+|NotInheritable\s+)*" +
        @"(?<kind>Class|Module|Interface|Structure|Enum)\s+(?<name>[A-Za-z_]\w*)",
        RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.IgnoreCase);

    /// <summary>The one-line synopsis of <paramref name="path"/>, or null when the file has none.</summary>
    public static string? Of(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length > MaxFileBytes) return null;

            string extension = info.Extension.ToLowerInvariant();
            if (extension is not (".cs" or ".vb" or ".md" or ".markdown")) return null;

            string text = File.ReadAllText(path);
            return extension switch
            {
                ".cs" => FromCSharp(text),
                ".vb" => FromVisualBasic(text),
                _ => FromMarkdown(text),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string? FromCSharp(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text, path: "", options: new CSharpParseOptions(kind: SourceCodeKind.Regular)).GetRoot();
        if (root is not CompilationUnitSyntax unit) return null;

        var members = unit.Members;
        while (true)
        {
            MemberDeclarationSyntax? first = null;
            foreach (var member in members)
            {
                if (member is BaseNamespaceDeclarationSyntax ns)
                {
                    members = ns.Members;
                    first = null;
                    break;
                }

                first = member;
                break;
            }

            if (first is null && members.Count == 0) return null;
            if (first is null) continue;

            string? fromDoc = SummaryText(first);
            if (fromDoc is not null) return fromDoc;

            string? kind = first switch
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
            if (kind is null) return null;

            string name = first switch
            {
                TypeDeclarationSyntax type => type.Identifier.Text + type.TypeParameterList?.ToString(),
                EnumDeclarationSyntax enumeration => enumeration.Identifier.Text,
                DelegateDeclarationSyntax del => del.Identifier.Text + del.TypeParameterList?.ToString(),
                _ => first.ToString(),
            };
            return Shorten($"{kind} {name}");
        }
    }

    private static string? SummaryText(MemberDeclarationSyntax member)
    {
        var trivia = member.GetLeadingTrivia().ToFullString();
        var match = SummaryTag.Match(trivia);
        if (!match.Success) return null;

        string raw = LineCommentPrefix.Replace(match.Groups["text"].Value, " ");
        string clean = Whitespace.Replace(Tag.Replace(raw, " "), " ").Trim();
        return clean.Length == 0 ? null : Shorten(clean);
    }

    private static string? FromVisualBasic(string text)
    {
        var match = VisualBasicType.Match(text);
        return match.Success
            ? Shorten($"{match.Groups["kind"].Value.ToLowerInvariant()} {match.Groups["name"].Value}")
            : null;
    }

    private static string? FromMarkdown(string text)
    {
        var match = MarkdownHeading.Match(text);
        return match.Success ? Shorten(match.Groups["text"].Value.Trim()) : null;
    }

    private static string Shorten(string text)
    {
        text = Whitespace.Replace(text, " ").Trim();
        if (text.Length <= MaxLength) return text;
        int cut = text.LastIndexOf(' ', MaxLength - 1);
        return (cut > 40 ? text[..cut] : text[..MaxLength]) + "…";
    }
}
