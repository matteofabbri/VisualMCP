using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FindSymbols;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Refactoring;

/// <summary>
/// Delete a file or a folder only when nothing outside it uses what it declares (Rider's "Safe
/// delete" extended to files and folders). It refuses, listing the uses, when a symbol leaks out;
/// a folder that holds anything but C# files is refused as well, because a .cs-only rule cannot
/// judge the rest. Preview by default: deletion is destructive.
/// </summary>
public interface ISafeDeleteFileService
{
    Task<RefactoringResult> DeleteFile(string filePath, bool dryRun, CancellationToken cancellationToken);
    Task<RefactoringResult> DeleteFolder(string folderPath, bool dryRun, CancellationToken cancellationToken);
}

public sealed class SafeDeleteFileService : ISafeDeleteFileService
{
    private readonly IRoslynWorkspace _workspace;
    public SafeDeleteFileService(IRoslynWorkspace workspace) => _workspace = workspace;

    public async Task<RefactoringResult> DeleteFile(string filePath, bool dryRun = true, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return new SafeDeleteFileResult { Error = "A file path is required." };

        var solution = await _workspace.EnsureSolutionLoadedAsync(cancellationToken);
        if (solution is null)
            return new SafeDeleteFileResult { Error = "No C# solution could be auto-located from the working directory." };

        string path;
        try { path = Path.GetFullPath(filePath); }
        catch (Exception ex) { return new SafeDeleteFileResult { Error = $"Invalid path '{filePath}': {ex.Message}" }; }

        var document = solution.Projects.SelectMany(project => project.Documents)
            .FirstOrDefault(candidate => candidate.FilePath is not null &&
                                         string.Equals(Path.GetFullPath(candidate.FilePath), path, StringComparison.OrdinalIgnoreCase));
        if (document is null)
            return new SafeDeleteFileResult { Error = $"{path} is not a document of the loaded solution." };

        var references = await ExternalReferencesAsync(solution, [document], path, cancellationToken);
        if (references.Count > 0)
            return new SafeDeleteFileResult
            {
                Error = $"{Path.GetFileName(path)} is used outside itself: {string.Join(", ", references.Take(10))}.",
                Uses = references.Take(20).ToList(),
                Hint = "Remove or move those uses first; nothing was deleted.",
            };

        if (!dryRun)
        {
            await RefactoringFileWriter.WriteAndUpdateAsync(_workspace, document,
                (await document.GetTextAsync(cancellationToken)).ToString(), cancellationToken);
            File.Delete(path);
            _workspace.TryRemoveDocument(document.Id);
        }

        return new SafeDeleteFileResult
        {
            Deleted = !dryRun,
            DryRun = dryRun,
            File = path,
            Declared = await DeclaredNamesAsync(document, cancellationToken),
            Note = dryRun
                ? "Preview only: pass dryRun=false to delete the file."
                : "File deleted and removed from the Roslyn model.",
        };
    }

    public async Task<RefactoringResult> DeleteFolder(string folderPath, bool dryRun = true, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            return new SafeDeleteFolderResult { Error = "A folder path is required." };

        var solution = await _workspace.EnsureSolutionLoadedAsync(cancellationToken);
        if (solution is null)
            return new SafeDeleteFolderResult { Error = "No C# solution could be auto-located from the working directory." };

        string folder;
        try { folder = Path.GetFullPath(folderPath); }
        catch (Exception ex) { return new SafeDeleteFolderResult { Error = $"Invalid path '{folderPath}': {ex.Message}" }; }

        if (!Directory.Exists(folder))
            return new SafeDeleteFolderResult { Error = $"Folder not found: {folder}" };

        var foreign = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (foreign.Count > 0)
            return new SafeDeleteFolderResult
            {
                Error = "The folder holds files that are not C#; a reference check cannot judge them.",
                ForeignFiles = foreign.Take(20).ToList(),
                Hint = "Delete them explicitly, or move them out of the folder first.",
            };

        var documents = solution.Projects.SelectMany(project => project.Documents)
            .Where(candidate => candidate.FilePath is not null &&
                                Path.GetFullPath(candidate.FilePath)
                                    .StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var references = await ExternalReferencesAsync(solution, documents, folder, cancellationToken);
        if (references.Count > 0)
            return new SafeDeleteFolderResult
            {
                Error = $"{references.Count} use(s) outside the folder keep its declarations alive.",
                Uses = references.Take(20).ToList(),
                Hint = "Nothing was deleted.",
            };

        if (!dryRun)
        {
            Directory.Delete(folder, recursive: true);
            foreach (var document in documents) _workspace.TryRemoveDocument(document.Id);
        }

        return new SafeDeleteFolderResult
        {
            Deleted = !dryRun,
            DryRun = dryRun,
            Folder = folder,
            Files = documents.Count,
            Note = dryRun
                ? "Preview only: pass dryRun=false to delete the folder."
                : "Folder deleted and its documents removed from the Roslyn model.",
        };
    }

    // ── helpers ──────────────────────────────────────────────────────────────
    private static async Task<List<string>> ExternalReferencesAsync(Solution solution, List<Document> documents,
        string boundary, CancellationToken cancellationToken)
    {
        var uses = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var document in documents)
        {
            var model = await document.GetSemanticModelAsync(cancellationToken);
            var root = await document.GetSyntaxRootAsync(cancellationToken);
            if (model is null || root is null) continue;

            var declarations = root.DescendantNodes()
                .OfType<MemberDeclarationSyntax>()
                .Where(member => member.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                .Where(member => member is not BaseNamespaceDeclarationSyntax)
                .ToList();

            foreach (var declaration in declarations)
            {
                var symbol = model.GetDeclaredSymbol(declaration, cancellationToken);
                if (symbol is null) continue;

                foreach (var reference in await SymbolFinder.FindReferencesAsync(symbol, solution, cancellationToken))
                {
                    foreach (var location in reference.Locations.Where(location => location.Location.IsInSource))
                    {
                        var file = location.Document.FilePath;
                        if (file is null) continue;
                        if (file.StartsWith(boundary + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(file, boundary, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var line = location.Location.GetLineSpan().StartLinePosition.Line + 1;
                        if (seen.Add($"{file}:{line}"))
                            uses.Add($"{Path.GetFileName(file)}:{line} ({symbol.Name})");
                    }
                }
            }
        }

        return uses;
    }

    private static async Task<List<string>> DeclaredNamesAsync(Document document, CancellationToken cancellationToken)
    {
        var model = await document.GetSemanticModelAsync(cancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (model is null || root is null) return [];

        return root.DescendantNodes()
            .OfType<MemberDeclarationSyntax>()
            .Where(member => member.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .Where(member => member is not BaseNamespaceDeclarationSyntax)
            .Select(member => model.GetDeclaredSymbol(member, cancellationToken)?.Name)
            .Where(name => name is not null)
            .Select(name => name!)
            .ToList();
    }
}
