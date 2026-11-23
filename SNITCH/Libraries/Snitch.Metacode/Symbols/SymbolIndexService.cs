using System.Diagnostics;
using Snitch.Storage;
using Snitch.Workspace;

namespace Snitch.Metacode.Symbols;

/// <summary>
/// The symbol index as a set of questions: build it, search it, and ask what an IDE
/// answers from it — where a member is declared, every place it is used and how, who uses it, what it
/// uses, what extends or implements it, and the outline of a file or a type.
/// </summary>
public interface ISymbolIndexService
{
    /// <summary>Indexes the documents whose content changed since the last build.</summary>
    Task<SymbolIndexResult> BuildAsync(string? projectName = null, bool force = false, CancellationToken cancellationToken = default);

    /// <summary>What the index holds and how fresh it is.</summary>
    SymbolIndexResult Status();

    /// <summary>Declarations whose name matches, with how many places use each of them.</summary>
    SymbolIndexResult Find(string query, string? kind = null, bool partial = false, int limit = 100);

    /// <summary>Everything the index knows about one symbol: its declarations, its uses by kind, its callers.</summary>
    SymbolIndexResult Describe(string symbol, int limit = 100);

    /// <summary>Every use of a symbol, with the kind of use and the member it happens inside.</summary>
    SymbolIndexResult References(string symbol, string? kind = null, int limit = 200);

    /// <summary>The members that use a symbol: the "find all references" list grouped by caller.</summary>
    SymbolIndexResult Callers(string symbol, int limit = 100);

    /// <summary>The symbols a member uses: the other half of the call hierarchy.</summary>
    SymbolIndexResult Callees(string symbol, int limit = 100);

    /// <summary>What a type extends and implements, and what extends and implements it.</summary>
    SymbolIndexResult Hierarchy(string symbol, int limit = 100);

    /// <summary>The members of a type, or every declaration in a file, in source order.</summary>
    SymbolIndexResult Outline(string? symbol = null, string? path = null, int limit = 500);

    /// <summary>
    /// The metacode tree of a declaration — or every tree of a file — read from the index: the same
    /// pseudocode the translator prints, stored per symbol when the document was indexed.
    /// </summary>
    SymbolIndexResult Metacode(string? symbol = null, string? path = null, int limit = 50);

    /// <summary>Non-public declarations nothing uses.</summary>
    SymbolIndexResult Unused(int limit = 200, string? kind = null);
}

public sealed class SymbolIndexService : ISymbolIndexService, IDisposable
{
    private readonly IRoslynWorkspace _workspace;
    private readonly IVisualMcpStore _store;
    private readonly SymbolIndexBuilder _builder;
    private readonly SymbolIndexStore _index = new();

    public SymbolIndexService(IRoslynWorkspace workspace, IVisualMcpStore store)
    {
        _workspace = workspace;
        _store = store;
        _builder = new SymbolIndexBuilder();
    }

    public async Task<SymbolIndexResult> BuildAsync(
        string? projectName = null, bool force = false, CancellationToken cancellationToken = default)
    {
        if (!TryOpen(out var error)) return error!;
        EnsureKeyFormat();

        var solution = await _workspace.EnsureSolutionLoadedAsync(cancellationToken);
        if (solution is null)
            return new SymbolIndexFailure
            {
                Error = "No C# solution could be auto-located from the working directory. Call load_solution first.",
            };

        var projects = solution.Projects
            .Where(project => projectName is null || project.Name.Equals(projectName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (projectName is not null && projects.Count == 0)
            return new SymbolIndexBuildResult
            {
                Error = $"No project '{projectName}'.",
                Projects = solution.Projects.Select(project => project.Name).ToList(),
            };

        var documents = projects
            .SelectMany(project => project.Documents
                .Where(document => document.FilePath is not null &&
                                   (document.FilePath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
                                    document.FilePath.EndsWith(".vb", StringComparison.OrdinalIgnoreCase)))
                .Select(document => (Project: project.Name, Document: document)))
            .ToList();

        var hashes = _index.Hashes();
        var stopwatch = Stopwatch.StartNew();

        int scanned = 0, indexed = 0, skipped = 0, unsupported = 0, declarations = 0, usages = 0;
        var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();

        await Parallel.ForEachAsync(
            documents,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Min(Environment.ProcessorCount, 8),
                CancellationToken = cancellationToken,
            },
            async (item, token) =>
            {
                Interlocked.Increment(ref scanned);
                var document = item.Document;
                var path = document.FilePath!;

                try
                {
                    var hash = await _builder.HashAsync(document, token);
                    if (!force && hashes.TryGetValue(path, out var stored) && string.Equals(stored, hash, StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref skipped);
                        return;
                    }

                    var facts = await _builder.BuildAsync(document, item.Project, hash, token);
                    if (facts is null)
                    {
                        // A language with no index frontend (F# leaves the workspace unloaded, and a
                        // document with no file path never gets here): counted, never silently dropped.
                        Interlocked.Increment(ref unsupported);
                        return;
                    }

                    await _index.ReplaceAsync(facts, token);
                    Interlocked.Increment(ref indexed);
                    Interlocked.Add(ref declarations, facts.Declarations.Count);
                    Interlocked.Add(ref usages, facts.Usages.Count);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    failures.Enqueue($"{Path.GetFileName(path)}: {exception.Message}");
                }
            });

        var pruned = projectName is null
            ? await _index.PruneAsync(documents.Select(item => item.Document.FilePath!).ToHashSet(StringComparer.OrdinalIgnoreCase), cancellationToken)
            : 0;

        var status = _index.Status();
        return new SymbolIndexBuildResult
        {
            Scanned = scanned,
            Indexed = indexed,
            Skipped = skipped,
            Unsupported = unsupported,
            Pruned = pruned,
            Failed = failures.Count,
            Failures = failures.Take(5).ToList(),
            Declarations = declarations,
            Usages = usages,
            Documents = status.Documents,
            Milliseconds = stopwatch.ElapsedMilliseconds,
            Database = _index.Path,
            Note = skipped > 0
                ? "Unchanged documents were skipped: their stored hash already matches the file."
                : "Every C# and Visual Basic document was indexed.",
        };
    }

    public SymbolIndexResult Status()
    {
        if (!TryOpen(out var error)) return error!;

        var status = _index.Status();
        return new SymbolIndexStatusResult
        {
            Database = _index.Path,
            Documents = status.Documents,
            Symbols = status.Symbols,
            Declarations = status.Declarations,
            Usages = status.Usages,
            DeclarationKinds = Rows(status.DeclarationKinds),
            UsageKinds = Rows(status.UsageKinds),
            Newest = status.Newest,
            Note = "Content hashes decide what to rebuild: a document whose hash matches its file is not re-indexed. " +
                   "C# and Visual Basic: a document in another language has no frontend yet.",
        };
    }

    public SymbolIndexResult Find(string query, string? kind = null, bool partial = false, int limit = 100)
    {
        if (string.IsNullOrWhiteSpace(query)) return new SymbolIndexFailure { Error = "A name to search for is required." };
        if (!TryOpen(out var error)) return error!;

        var declarations = _index.DeclarationsByName(query.Trim(), partial, kind, limit);
        var totals = _index.UsageTotals(declarations.Select(declaration => declaration.Key).Distinct().ToList());

        return new SymbolFindResult
        {
            Query = query,
            Partial = partial,
            Kind = kind,
            Count = declarations.Count,
            Matches = declarations.Select(declaration => new SymbolMatchRow(
                declaration.Key,
                declaration.Name,
                declaration.Display,
                declaration.Kind,
                declaration.Signature,
                declaration.Accessibility,
                declaration.Modifiers,
                declaration.Summary,
                declaration.ContainerName,
                declaration.Project,
                declaration.Path,
                declaration.Line,
                declaration.Column,
                totals.GetValueOrDefault(declaration.Key))).ToList(),
            Note = partial
                ? "Substring search on the declaration name. Uses count every recorded use except the override and implement relationships."
                : "Exact declaration-name search. Use partial=true for a substring search, or action=describe for one symbol in full.",
        };
    }

    public SymbolIndexResult Describe(string symbol, int limit = 100)
    {
        if (!TryOpen(out var error)) return error!;
        var declarations = Resolve(symbol, out error);
        if (error is not null) return error;

        var symbols = new List<SymbolDetailRow>();
        foreach (var group in declarations.GroupBy(declaration => declaration.Key, StringComparer.Ordinal))
        {
            var first = group.First();
            symbols.Add(new SymbolDetailRow(
                group.Key,
                first.Name,
                first.Display,
                first.Kind,
                first.Signature,
                first.Accessibility,
                first.Modifiers,
                first.Summary,
                first.ContainerName,
                first.Namespace,
                first.Project,
                first.IsStatic,
                first.IsAbstract,
                first.IsVirtual,
                first.IsOverride,
                first.IsExtension,
                group.Select(Location).ToList(),
                Rows(_index.UsageCounts(group.Key)),
                CallerRows(group.Key, Math.Min(limit, 25))));
        }

        return new SymbolDescribeResult
        {
            Query = symbol,
            Count = symbols.Count,
            Symbols = symbols,
            Note = "uses counts every recorded use by kind, including the override and implement relationships.",
        };
    }

    public SymbolIndexResult References(string symbol, string? kind = null, int limit = 200)
    {
        if (!TryOpen(out var error)) return error!;
        var declarations = Resolve(symbol, out error);
        if (error is not null) return error;

        var keys = declarations.Select(declaration => declaration.Key).Distinct(StringComparer.Ordinal).ToList();
        var usages = keys
            .SelectMany(key => _index.UsagesOf(key, kind, limit))
            .OrderBy(usage => usage.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(usage => usage.Line)
            .ThenBy(usage => usage.Column)
            .ToList();

        var byKind = keys
            .SelectMany(key => _index.UsageCounts(key))
            .Where(count => kind is null || string.Equals(count.Kind, kind, StringComparison.OrdinalIgnoreCase))
            .GroupBy(count => count.Kind, StringComparer.Ordinal)
            .Select(group => new SymbolKindRow(group.Key, group.Sum(count => count.Count)))
            .OrderByDescending(row => row.Count)
            .ToList();

        var lines = new Dictionary<string, string[]?>(StringComparer.OrdinalIgnoreCase);
        return new SymbolReferencesResult
        {
            Query = symbol,
            Keys = keys,
            Count = usages.Count,
            ByKind = byKind,
            References = usages.Select(usage => new SymbolReferenceRow(
                usage.Kind,
                SymbolKeys.Display(usage.SymbolKey),
                usage.SymbolKey,
                Lookup(usage.ContainerKey).Name,
                usage.ContainerKey,
                usage.Path,
                usage.Line,
                usage.Column,
                usage.Start,
                usage.Length,
                Snippet(lines, usage))).ToList(),
            Note = "container is the member the use happens inside. snippet is the source line, or null when the file is gone.",
        };
    }

    public SymbolIndexResult Callers(string symbol, int limit = 100)
    {
        if (!TryOpen(out var error)) return error!;
        var declarations = Resolve(symbol, out error);
        if (error is not null) return error;

        var merged = new Dictionary<string, (int Uses, SortedSet<string> Kinds)>(StringComparer.Ordinal);
        foreach (var key in declarations.Select(declaration => declaration.Key).Distinct(StringComparer.Ordinal))
        {
            foreach (var container in _index.ContainersOf(key, limit))
            {
                if (!merged.TryGetValue(container.ContainerKey, out var entry))
                    entry = (0, new SortedSet<string>(StringComparer.Ordinal));

                entry.Uses += container.Count;
                foreach (var kind in container.Kinds.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    entry.Kinds.Add(kind);

                merged[container.ContainerKey] = entry;
            }
        }

        var callers = merged
            .OrderByDescending(pair => pair.Value.Uses)
            .Take(limit)
            .Select(pair =>
            {
                var location = Lookup(pair.Key);
                return new SymbolCallerRow(
                    location.Name,
                    pair.Key,
                    location.Kind,
                    location.File is not null,
                    location.File,
                    location.Line,
                    location.Column,
                    pair.Value.Uses,
                    pair.Value.Kinds.ToList());
            })
            .ToList();

        return new SymbolCallersResult
        {
            Query = symbol,
            Count = callers.Count,
            Callers = callers,
            Note = "One row per member that uses the symbol, with how it uses it. Relationships (override, implement) are not calls and are listed by action=hierarchy.",
        };
    }

    public SymbolIndexResult Callees(string symbol, int limit = 100)
    {
        if (!TryOpen(out var error)) return error!;
        var declarations = Resolve(symbol, out error);
        if (error is not null) return error;

        var merged = new Dictionary<string, (string Name, int Uses, SortedSet<string> Kinds)>(StringComparer.Ordinal);
        foreach (var key in declarations.Select(declaration => declaration.Key).Distinct(StringComparer.Ordinal))
        {
            foreach (var target in _index.TargetsOf(key, limit))
            {
                if (!merged.TryGetValue(target.SymbolKey, out var entry))
                    entry = (target.Name, 0, new SortedSet<string>(StringComparer.Ordinal));

                entry.Uses += target.Count;
                foreach (var kind in target.Kinds.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    entry.Kinds.Add(kind);

                merged[target.SymbolKey] = entry;
            }
        }

        var callees = merged
            .OrderByDescending(pair => pair.Value.Uses)
            .Take(limit)
            .Select(pair =>
            {
                var location = Lookup(pair.Key);
                return new SymbolCalleeRow(
                    location.Name,
                    pair.Value.Name,
                    pair.Key,
                    location.Kind,
                    location.File is not null,
                    location.File,
                    location.Line,
                    pair.Value.Uses,
                    pair.Value.Kinds.ToList());
            })
            .ToList();

        return new SymbolCalleesResult
        {
            Query = symbol,
            Count = callees.Count,
            Callees = callees,
            Note = "declared=false means the symbol is outside the solution (a framework type): the index knows the use, not its declaration.",
        };
    }

    public SymbolIndexResult Hierarchy(string symbol, int limit = 100)
    {
        if (!TryOpen(out var error)) return error!;
        var declarations = Resolve(symbol, out error);
        if (error is not null) return error;

        var symbols = new List<SymbolHierarchyRow>();
        foreach (var group in declarations.GroupBy(declaration => declaration.Key, StringComparer.Ordinal))
        {
            var first = group.First();
            symbols.Add(new SymbolHierarchyRow(
                group.Key,
                first.Name,
                first.Kind,
                first.Display,
                first.Path,
                first.Line,
                Edges(group.Key, SymbolUsageKind.Inherit, incoming: false, limit),
                Edges(group.Key, SymbolUsageKind.Implement, incoming: false, limit),
                Edges(group.Key, SymbolUsageKind.Inherit, incoming: true, limit),
                Edges(group.Key, SymbolUsageKind.Implement, incoming: true, limit),
                Edges(group.Key, SymbolUsageKind.Override, incoming: false, limit),
                Edges(group.Key, SymbolUsageKind.Override, incoming: true, limit)));
        }

        return new SymbolHierarchyResult
        {
            Query = symbol,
            Count = symbols.Count,
            Symbols = symbols,
            Note = "implementedBy on an interface member lists the members that implement it; extendedBy on a class lists its derived types.",
        };
    }

    public SymbolIndexResult Outline(string? symbol = null, string? path = null, int limit = 500)
    {
        if (!TryOpen(out var error)) return error!;

        if (!string.IsNullOrWhiteSpace(path))
        {
            var declarations = _index.DeclarationsByPath(path.Trim(), limit);
            return new SymbolOutlineResult
            {
                Path = path,
                Count = declarations.Count,
                Members = declarations.Select(Member).ToList(),
                Note = "Every declaration the index holds for that file, in source order.",
            };
        }

        if (string.IsNullOrWhiteSpace(symbol))
            return new SymbolIndexFailure { Error = "Pass a type or member name, or a file path." };

        var resolved = Resolve(symbol, out error);
        if (error is not null) return error;

        var members = new List<SymbolMemberRow>();
        foreach (var key in resolved.Select(declaration => declaration.Key).Distinct(StringComparer.Ordinal))
        {
            members.AddRange(_index.DeclarationsByKey(key, limit).Select(Member));
            members.AddRange(_index.DeclarationsInContainer(key, limit).Select(Member));
        }

        return new SymbolOutlineResult
        {
            Symbol = symbol,
            Count = members.Count,
            Members = members,
            Note = "The declaration itself (once per partial part) followed by its members, in source order.",
        };
    }

    public SymbolIndexResult Metacode(string? symbol = null, string? path = null, int limit = 50)
    {
        if (!TryOpen(out var error)) return error!;

        if (!string.IsNullOrWhiteSpace(path))
        {
            var trees = _index.MetacodeInPath(path.Trim(), limit);
            return new SymbolMetacodeResult
            {
                Path = path,
                Count = trees.Count,
                Trees = trees.Select(Tree).ToList(),
                Note = "One tree per declaration the index holds for that file, in source order: a type's tree nests its members.",
            };
        }

        if (string.IsNullOrWhiteSpace(symbol))
            return new SymbolIndexFailure { Error = "Pass a type or member name, or a file path." };

        var declarations = Resolve(symbol, out error);
        if (error is not null) return error;

        var found = declarations
            .Select(declaration => declaration.Key)
            .Distinct(StringComparer.Ordinal)
            .SelectMany(key => _index.MetacodeOf(key, 1))
            .ToList();

        return new SymbolMetacodeResult
        {
            Query = symbol,
            Count = found.Count,
            Trees = found.Select(Tree).ToList(),
            Note = "The canonical pseudocode of that declaration, generated when the document was indexed: " +
                   "a type carries its members, a member prints only itself. Rebuild the index after edits.",
        };
    }

    public SymbolIndexResult Unused(int limit = 200, string? kind = null)
    {
        if (!TryOpen(out var error)) return error!;

        var declarations = _index.Unused(limit, kind);
        return new SymbolUnusedResult
        {
            Count = declarations.Count,
            Declarations = declarations.Select(declaration => new SymbolUnusedRow(
                declaration.Name,
                declaration.Kind,
                declaration.Signature,
                declaration.Accessibility,
                declaration.ContainerName,
                declaration.Path,
                declaration.Line)).ToList(),
            Note = "Only non-public declarations are listed, and only uses the index knows about: reflection, " +
                   "serializers, generated code and anything outside the solution are invisible to it.",
        };
    }

    public void Dispose() => _index.Dispose();

    /// <summary>
    /// The key format is part of what a row means. When it changes — a normalized global prefix, a
    /// special type spelled the same in both languages — rows written by the old format would never
    /// match a new key, and the unchanged-file skip would keep them forever. The index is dropped once;
    /// the rebuild reads the files, so nothing is lost.
    /// </summary>
    private const string KeyFormatVersion = "2";

    private void EnsureKeyFormat()
    {
        if (_store.Get("symbol-index:key-format") is { Value: KeyFormatVersion }) return;

        _index.Clear();
        _store.Set("symbol-index:key-format", KeyFormatVersion, "key-format");
    }

    // ── resolution and shaping ──────────────────────────────────────────────

    private bool TryOpen(out SymbolIndexFailure? error)
    {
        error = null;

        var database = _store.EnsureMetacodeDatabase();
        if (database is null)
        {
            error = new SymbolIndexFailure
            {
                Error = "No solution is loaded, so there is no index database. Call load_solution first.",
            };
            return false;
        }

        if (_index.Open(database)) return true;

        error = new SymbolIndexFailure
        {
            Error = "The index database could not be opened (is the solution folder writable?).",
            Database = database,
        };
        return false;
    }

    /// <summary>
    /// Turns what a caller typed into the declarations it names: the full key first, then the exact
    /// name, then — for a qualified name like <c>C.Add</c> — the name plus the qualifier, so a symbol
    /// whose name appears in several types can still be named unambiguously.
    /// </summary>
    private IReadOnlyList<SymbolDeclaration> Resolve(string query, out SymbolIndexFailure? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(query))
        {
            error = new SymbolIndexFailure { Error = "A symbol name is required." };
            return [];
        }

        var text = query.Trim();
        var declarations = _index.DeclarationsByKey(text, 50);
        if (declarations.Count == 0) declarations = _index.DeclarationsByName(text, partial: false, kind: null, 50);

        if (declarations.Count == 0 && text.Contains('.', StringComparison.Ordinal))
        {
            var separator = text.LastIndexOf('.');
            var name = text[(separator + 1)..];
            var qualifier = text[..separator];

            var named = _index.DeclarationsByName(name, partial: false, kind: null, 50);
            var qualified = named.Where(declaration => Matches(declaration.ContainerName, qualifier)).ToList();

            declarations = qualified.Count > 0 ? qualified : named;
        }

        if (declarations.Count > 0) return declarations;

        error = new SymbolIndexFailure
        {
            Query = query,
            Error = "The index has no declaration with that name. Build it (action=build) or search with action=find.",
        };
        return [];
    }

    /// <summary>Whether a declaration's container is the qualifier: <c>Square</c>, <c>Ns.C</c> or <c>global::Ns.C</c>.</summary>
    private static bool Matches(string containerName, string qualifier)
    {
        var name = containerName.StartsWith("global::", StringComparison.Ordinal)
            ? containerName["global::".Length..]
            : containerName;

        return name.Equals(qualifier, StringComparison.Ordinal) ||
               name.EndsWith("." + qualifier, StringComparison.Ordinal);
    }

    private KeyInfo Lookup(string key)
    {
        if (string.IsNullOrEmpty(key)) return new KeyInfo(key, null, null, null, null, null);

        var declaration = _index.DeclarationsByKey(key, 1).FirstOrDefault();
        return declaration is null
            ? new KeyInfo(key, SymbolKeys.Display(key), null, null, null, null)
            : new KeyInfo(key, declaration.Display, declaration.Kind, declaration.Path, declaration.Line, declaration.Column);
    }

    private List<SymbolCallerRow> CallerRows(string key, int limit)
    {
        var rows = new List<SymbolCallerRow>();

        foreach (var container in _index.ContainersOf(key, limit))
        {
            var location = Lookup(container.ContainerKey);
            rows.Add(new SymbolCallerRow(
                location.Name,
                container.ContainerKey,
                location.Kind,
                null,
                location.File,
                location.Line,
                null,
                container.Count,
                container.Kinds.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()));
        }

        return rows;
    }

    private List<SymbolEdgeRow> Edges(string key, string kind, bool incoming, int limit)
    {
        var edges = new List<SymbolEdgeRow>();

        foreach (var (edgeKey, edgeName) in _index.Relationship(key, kind, incoming, limit))
        {
            var location = Lookup(edgeKey);
            edges.Add(new SymbolEdgeRow(
                edgeKey,
                edgeName.Length > 0 ? edgeName : location.Name ?? edgeKey,
                location.Kind,
                location.File is not null,
                location.File,
                location.Line));
        }

        return edges;
    }

    private static SymbolLocationRow Location(SymbolDeclaration declaration) => new(
        declaration.Path,
        declaration.Line,
        declaration.Column,
        declaration.Start,
        declaration.Length,
        declaration.EndLine,
        declaration.EndColumn,
        declaration.Project);

    private static SymbolMemberRow Member(SymbolDeclaration declaration) => new(
        declaration.Name,
        declaration.Kind,
        declaration.Signature,
        declaration.Accessibility,
        declaration.Modifiers,
        declaration.Summary,
        declaration.Line,
        declaration.Column);

    private static SymbolTreeRow Tree(SymbolMetacode tree) => new(
        tree.SymbolKey,
        tree.Name,
        tree.Kind,
        tree.Path,
        tree.Line,
        tree.Text);

    private static List<SymbolKindRow> Rows(IReadOnlyList<SymbolKindCount> counts) =>
        counts.Select(count => new SymbolKindRow(count.Kind, count.Count)).ToList();

    /// <summary>The source line a use sits on, read once per file and never more than 200 files per call.</summary>
    private static string? Snippet(Dictionary<string, string[]?> cache, SymbolUsage usage)
    {
        const int CacheLimit = 200;

        if (!cache.TryGetValue(usage.Path, out var lines))
        {
            try
            {
                lines = File.ReadAllLines(usage.Path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                lines = null;
            }

            if (cache.Count < CacheLimit) cache[usage.Path] = lines;
        }

        if (lines is null || usage.Line < 1 || usage.Line > lines.Length) return null;

        var text = lines[usage.Line - 1].Trim();
        return text.Length > 200 ? text[..200] : text;
    }

    /// <summary>Where a key is declared, when the index knows: a container outside the solution has no file.</summary>
    private sealed record KeyInfo(string Key, string? Name, string? Kind, string? File, int? Line, int? Column);
}
