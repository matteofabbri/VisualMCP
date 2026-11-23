using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using Snitch.Languages.CSharp.Analysis;
using Snitch.Workspace;

namespace Snitch.Languages.CSharp.Navigation;

public interface INavigationService
{
    Task<FindSymbolResult> FindSymbolAsync(string symbolName, bool partialMatch, bool fuzzy = true);
    Task<FindReferencesResult> FindReferencesAsync(string symbolName, string? kind);
    Task<FindImplementationsResult> FindImplementationsAsync(string interfaceName);
    Task<FindCallersResult> FindCallersAsync(string symbolName, string? containingType);
    Task<FindDerivedTypesResult> FindDerivedTypesAsync(string typeName, bool transitive);
    Task<GetTypeMembersResult> GetTypeMembersAsync(string typeName, bool includeInherited);
    Task<SymbolInfoResult> GetSymbolInfoAsync(string filePath, int line, int column);
}

public sealed class NavigationService : INavigationService
{
    private readonly IRoslynWorkspace _workspace;
    public NavigationService(IRoslynWorkspace workspace) => _workspace = workspace;

    private async Task<(Microsoft.CodeAnalysis.Solution? sln, string? err)> SolutionAsync()
    {
        var solution = await _workspace.EnsureSolutionLoadedAsync();
        if (solution is null)
            return (null, "No C# solution could be auto-located from the working directory. Provide an explicit path to the .sln/.slnx.");
        return (solution, null);
    }

    // ── find_symbol ───────────────────────────────────────────────────────────
    public async Task<FindSymbolResult> FindSymbolAsync(string symbolName, bool partialMatch, bool fuzzy = true)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new FindSymbolResult { Error = err };

        if (string.IsNullOrWhiteSpace(symbolName))
            return new FindSymbolResult { Error = "A symbol name is required." };

        var collected = new Dictionary<string, (ISymbol Symbol, int Rank, bool Generated)>(StringComparer.Ordinal);

        void Collect(IEnumerable<ISymbol> symbols, Func<string, int> rank, bool generated = false)
        {
            foreach (var symbol in symbols)
            {
                var key = symbol.ToDisplayString() + "@" +
                          (symbol.Locations.FirstOrDefault(location => location.IsInSource)?.SourceTree?.FilePath ?? "") + "@" +
                          (symbol.Locations.FirstOrDefault(location => location.IsInSource)?.GetLineSpan().StartLinePosition.Line ?? -1);

                if (collected.TryGetValue(key, out var existing) && existing.Rank >= rank(symbol.Name)) continue;
                collected[key] = (symbol, rank(symbol.Name), generated);
            }
        }

        var exact = await SymbolFinder.FindSourceDeclarationsAsync(
            solution!, symbolName, ignoreCase: true, filter: SymbolFilter.TypeAndMember);
        Collect(exact, name => name.Equals(symbolName, StringComparison.OrdinalIgnoreCase) ? 4
            : name.StartsWith(symbolName, StringComparison.OrdinalIgnoreCase) ? 3 : 1);

        if (partialMatch)
        {
            var contains = await SymbolFinder.FindSourceDeclarationsAsync(
                solution!, name => name.Contains(symbolName, StringComparison.OrdinalIgnoreCase),
                SymbolFilter.TypeAndMember);
            Collect(contains, name => 1);
        }

        // CamelHumps: 'CPS' finds CheckParameterSafety. Considered when the query looks like acronym
        // (two or more capitals), which is the only case where uppercase letters identify a name.
        if (symbolName.Count(char.IsUpper) >= 2)
        {
            var humps = await SymbolFinder.FindSourceDeclarationsAsync(
                solution!, name => CamelHumps(name).Contains(symbolName, StringComparison.OrdinalIgnoreCase),
                SymbolFilter.TypeAndMember);
            Collect(humps, _ => 2);
        }

        // Fuzzy: only as a fallback, when nothing above matched. The query is a subsequence of the
        // name ('custord' → CustomerOrder), which is the typo/memory-assist case a fuzzy search is for;
        // running it on every lookup would enumerate every declaration to add noise to a good result.
        var fuzzyFallback = false;
        if (collected.Count == 0 && fuzzy && symbolName.Length >= 2)
        {
            fuzzyFallback = true;
            var approximate = await SymbolFinder.FindSourceDeclarationsAsync(
                solution!, name => IsSubsequence(name, symbolName), SymbolFilter.TypeAndMember);
            Collect(approximate, _ => 0);
        }

        // Source generators: their trees are in the compilation but no document points at them, so the
        // source-declaration search above cannot see them. This is the half of the model it misses.
        var generated = await GeneratedSourcesService.FindDeclarationsAsync(
            solution!.Projects, symbolName, maxResults: 50);
        foreach (var declaration in generated)
        {
            // A contains match is what partialMatch asks for; without it the source search does not add one either.
            if (declaration.Rank == GeneratedSourcesService.ContainsMatch && !partialMatch) continue;
            Collect([declaration.Symbol], _ => declaration.Rank, generated: true);
        }

        var matches = collected.Values
            .OrderByDescending(entry => entry.Rank)
            .ThenBy(entry => entry.Symbol.Name, StringComparer.OrdinalIgnoreCase)
            .Select(entry =>
            {
                var symbol = entry.Symbol;
                var loc = symbol.Locations.FirstOrDefault(location => location.IsInSource);
                return new NavigationSymbolRow(
                    symbol.Name,
                    symbol.Kind.ToString(),
                    symbol.ContainingType?.ToDisplayString(),
                    symbol.ContainingNamespace?.ToDisplayString(),
                    symbol.ToDisplayString(),
                    loc?.SourceTree?.FilePath,
                    loc?.GetLineSpan().StartLinePosition.Line + 1,
                    entry.Generated,
                    entry.Rank switch
                    {
                        4 => "exact",
                        3 => "prefix",
                        2 => "camelHumps",
                        1 => "contains",
                        _ => "fuzzy",
                    });
            })
            .ToList();

        return new FindSymbolResult
        {
            SymbolName = symbolName,
            PartialMatch = partialMatch,
            CamelHumps = symbolName.Count(char.IsUpper) >= 2,
            FuzzyFallback = fuzzyFallback,
            MatchCount = matches.Count,
            Matches = matches,
            Hint = fuzzyFallback && matches.Count == 0
                ? "No declaration matched, even approximately. Check the spelling, or search the text with text_index."
                : null,
        };
    }

    /// <summary>The uppercase letters of a name: 'CheckParameterSafety' → 'CPS'.</summary>
    private static string CamelHumps(string name) => new(name.Where(char.IsUpper).ToArray());

    /// <summary>Whether every character of <paramref name="query"/> appears in <paramref name="name"/>, in order.</summary>
    private static bool IsSubsequence(string name, string query)
    {
        var position = 0;
        foreach (var character in name)
        {
            if (position < query.Length && char.ToLowerInvariant(character) == char.ToLowerInvariant(query[position]))
                position++;
            if (position == query.Length) return true;
        }

        return false;
    }

    // ── find_references ───────────────────────────────────────────────────────
    public async Task<FindReferencesResult> FindReferencesAsync(string symbolName, string? kind)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new FindReferencesResult { Error = err };

        var declarations = await SymbolFinder.FindSourceDeclarationsAsync(
            solution!, name => name.Equals(symbolName, StringComparison.OrdinalIgnoreCase), SymbolFilter.All);

        if (kind is not null)
            declarations = declarations.Where(s => s.Kind.ToString().Equals(kind, StringComparison.OrdinalIgnoreCase));

        var symbols = declarations.ToList();
        if (symbols.Count == 0)
            return new FindReferencesResult { Error = $"No symbol named '{symbolName}' found." };

        var results = new List<ReferenceGroup>();
        foreach (var symbol in symbols)
        {
            var refs = await SymbolFinder.FindReferencesAsync(symbol, solution!);
            foreach (var refGroup in refs)
            {
                var locations = refGroup.Locations.Select(l => new ReferenceLocation(
                    l.Document.FilePath,
                    l.Location.GetLineSpan().StartLinePosition.Line + 1,
                    l.Location.GetLineSpan().StartLinePosition.Character + 1))
                    .OrderBy(l => l.FilePath).ThenBy(l => l.Line).ToList();

                results.Add(new ReferenceGroup(symbol.ToDisplayString(), symbol.Kind.ToString(), locations.Count, locations));
            }
        }

        return new FindReferencesResult { SymbolName = symbolName, SymbolsFound = symbols.Count, Results = results };
    }

    // ── find_implementations ──────────────────────────────────────────────────
    public async Task<FindImplementationsResult> FindImplementationsAsync(string interfaceName)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new FindImplementationsResult { Error = err };

        var candidates = await SymbolFinder.FindSourceDeclarationsAsync(
            solution!,
            name => name.Equals(interfaceName, StringComparison.OrdinalIgnoreCase) || name.Equals(StripLeadingI(interfaceName), StringComparison.OrdinalIgnoreCase),
            SymbolFilter.Type);

        var interfaces = candidates.OfType<INamedTypeSymbol>().Where(s => s.TypeKind == TypeKind.Interface).ToList();
        if (interfaces.Count == 0)
            return new FindImplementationsResult
            {
                Error = $"No interface named '{interfaceName}' found in the loaded solution.",
            };

        var results = new List<InterfaceImplementationRow>();
        foreach (var iface in interfaces)
        {
            var implementors = await SymbolFinder.FindImplementationsAsync(iface, solution!);
            var typeResults = new List<InterfaceImplementor>();
            foreach (var impl in implementors.OfType<INamedTypeSymbol>())
            {
                var loc = impl.Locations.FirstOrDefault(l => l.IsInSource);
                var memberImpls = new List<InterfaceMemberImplementation>();
                foreach (var ifaceMember in iface.GetMembers())
                {
                    var implMember = impl.FindImplementationForInterfaceMember(ifaceMember);
                    if (implMember is null) continue;
                    var mLoc = implMember.Locations.FirstOrDefault(l => l.IsInSource);
                    memberImpls.Add(new InterfaceMemberImplementation(
                        ifaceMember.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                        implMember.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                        mLoc?.SourceTree?.FilePath,
                        mLoc?.GetLineSpan().StartLinePosition.Line + 1,
                        IsExplicitImplementation(implMember)));
                }
                typeResults.Add(new InterfaceImplementor(
                    impl.ToDisplayString(),
                    impl.TypeKind.ToString(),
                    loc?.SourceTree?.FilePath,
                    loc?.GetLineSpan().StartLinePosition.Line + 1,
                    memberImpls));
            }
            results.Add(new InterfaceImplementationRow(
                iface.ToDisplayString(),
                iface.Locations.FirstOrDefault(l => l.IsInSource)?.SourceTree?.FilePath,
                iface.GetMembers().Length,
                typeResults.Count,
                typeResults));
        }

        return new FindImplementationsResult
        {
            InterfaceName = interfaceName,
            MatchedInterfaces = results.Count,
            Results = results,
        };
    }

    private static bool IsExplicitImplementation(ISymbol symbol) => symbol switch
    {
        IMethodSymbol m => m.ExplicitInterfaceImplementations.Length > 0,
        IPropertySymbol p => p.ExplicitInterfaceImplementations.Length > 0,
        IEventSymbol e => e.ExplicitInterfaceImplementations.Length > 0,
        _ => false,
    };

    private static string StripLeadingI(string name) =>
        name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]) ? name[1..] : name;

    // ── find_callers ──────────────────────────────────────────────────────────
    public async Task<FindCallersResult> FindCallersAsync(string symbolName, string? containingType)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new FindCallersResult { Error = err };

        var candidates = await SymbolFinder.FindSourceDeclarationsAsync(
            solution!, name => name.Equals(symbolName, StringComparison.OrdinalIgnoreCase), SymbolFilter.Member);

        var symbols = candidates.Where(s => containingType is null || (s.ContainingType?.Name.Equals(containingType, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        if (symbols.Count == 0) return new FindCallersResult { Error = $"No member named '{symbolName}' found." };

        var results = new List<CallerGroup>();
        foreach (var symbol in symbols)
        {
            var callers = await SymbolFinder.FindCallersAsync(symbol, solution!);
            var callerList = callers.Where(c => c.IsDirect).Select(c =>
            {
                var callerLoc = c.CallingSymbol.Locations.FirstOrDefault(l => l.IsInSource);
                var callSites = c.Locations.Select(l => new CallSite(
                    l.SourceTree?.FilePath,
                    l.GetLineSpan().StartLinePosition.Line + 1)).ToList();
                return new CallerRow(
                    c.CallingSymbol.ToDisplayString(),
                    c.CallingSymbol.Kind.ToString(),
                    callerLoc?.SourceTree?.FilePath,
                    callerLoc?.GetLineSpan().StartLinePosition.Line + 1,
                    callSites);
            }).OrderBy(c => c.Caller).ToList();

            results.Add(new CallerGroup(symbol.ToDisplayString(), symbol.Kind.ToString(), callerList.Count, callerList));
        }

        return new FindCallersResult { SymbolName = symbolName, MatchCount = results.Count, Results = results };
    }

    // ── find_derived_types ────────────────────────────────────────────────────
    public async Task<FindDerivedTypesResult> FindDerivedTypesAsync(string typeName, bool transitive)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new FindDerivedTypesResult { Error = err };

        var candidates = await SymbolFinder.FindSourceDeclarationsAsync(
            solution!, name => name.Equals(typeName, StringComparison.OrdinalIgnoreCase), SymbolFilter.Type);

        var types = candidates.OfType<INamedTypeSymbol>().ToList();
        if (types.Count == 0) return new FindDerivedTypesResult { Error = $"Type '{typeName}' not found in the loaded solution." };

        var results = new List<DerivedTypesRow>();
        foreach (var type in types)
        {
            IEnumerable<INamedTypeSymbol> derived = type.TypeKind == TypeKind.Interface
                ? await SymbolFinder.FindDerivedInterfacesAsync(type, solution!, transitive)
                : await SymbolFinder.FindDerivedClassesAsync(type, solution!, transitive);

            var derivedList = derived.Select(d =>
            {
                var loc = d.Locations.FirstOrDefault(l => l.IsInSource);
                return new DerivedTypeRow(
                    d.ToDisplayString(),
                    d.TypeKind.ToString(),
                    d.DeclaredAccessibility.ToString(),
                    d.IsAbstract,
                    d.IsSealed,
                    loc?.SourceTree?.FilePath,
                    loc?.GetLineSpan().StartLinePosition.Line + 1);
            }).OrderBy(d => d.Name).ToList();

            results.Add(new DerivedTypesRow(
                type.ToDisplayString(),
                type.TypeKind.ToString(),
                derivedList.Count,
                transitive,
                derivedList));
        }

        return new FindDerivedTypesResult { TypeName = typeName, MatchCount = results.Count, Results = results };
    }

    // ── get_type_members ──────────────────────────────────────────────────────
    public async Task<GetTypeMembersResult> GetTypeMembersAsync(string typeName, bool includeInherited)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new GetTypeMembersResult { Error = err };

        var candidates = await SymbolFinder.FindSourceDeclarationsAsync(
            solution!, name => name.Equals(typeName, StringComparison.OrdinalIgnoreCase), SymbolFilter.Type);

        var types = candidates.OfType<INamedTypeSymbol>().ToList();
        if (types.Count == 0) return new GetTypeMembersResult { Error = $"Type '{typeName}' not found in the loaded solution." };

        var results = types.Select(type =>
        {
            var members = (includeInherited ? type.GetMembers().Concat(GetInheritedMembers(type)) : type.GetMembers())
                .Where(m => m.Kind != SymbolKind.NamedType)
                .Select(m => new TypeMemberRow(
                    m.Name,
                    m.Kind.ToString(),
                    m.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                    m.DeclaredAccessibility.ToString(),
                    m.IsStatic,
                    m.IsAbstract,
                    m.IsOverride,
                    m.IsVirtual,
                    m.GetDocumentationCommentXml()?.Trim() is { Length: > 0 } d ? d : null,
                    m.Locations.FirstOrDefault(l => l.IsInSource)?.SourceTree?.FilePath,
                    m.Locations.FirstOrDefault(l => l.IsInSource)?.GetLineSpan().StartLinePosition.Line + 1))
                .OrderBy(m => m.Kind).ThenBy(m => m.Name).ToList();

            var loc = type.Locations.FirstOrDefault(l => l.IsInSource);
            return new TypeMembersRow(
                type.ToDisplayString(),
                type.TypeKind.ToString(),
                type.DeclaredAccessibility.ToString(),
                type.BaseType?.ToDisplayString(),
                type.Interfaces.Select(i => i.ToDisplayString()).ToList(),
                type.GetDocumentationCommentXml()?.Trim() is { Length: > 0 } doc ? doc : null,
                loc?.SourceTree?.FilePath,
                loc?.GetLineSpan().StartLinePosition.Line + 1,
                members.Count,
                members);
        }).ToList();

        return new GetTypeMembersResult { TypeName = typeName, MatchCount = results.Count, Results = results };
    }

    private static IEnumerable<ISymbol> GetInheritedMembers(INamedTypeSymbol type)
    {
        var current = type.BaseType;
        while (current is not null && current.SpecialType != SpecialType.System_Object)
        {
            foreach (var m in current.GetMembers()) yield return m;
            current = current.BaseType;
        }
    }

    // ── get_symbol_info ───────────────────────────────────────────────────────
    public async Task<SymbolInfoResult> GetSymbolInfoAsync(string filePath, int line, int column)
    {
        var (solution, err) = await SolutionAsync();
        if (err is not null) return new SymbolInfoResult { Error = err };

        var document = solution!.Projects.SelectMany(p => p.Documents)
            .FirstOrDefault(d => string.Equals(d.FilePath, Path.GetFullPath(filePath), StringComparison.OrdinalIgnoreCase));
        if (document is null)
            return new SymbolInfoResult { Error = $"File '{filePath}' is not part of the loaded solution." };

        var text = await document.GetTextAsync();
        if (line < 1 || line > text.Lines.Count)
            return new SymbolInfoResult { Error = $"Line {line} is out of range (file has {text.Lines.Count} lines)." };

        var textLine = text.Lines[line - 1];
        var col = Math.Clamp(column - 1, 0, Math.Max(0, textLine.End - textLine.Start - 1));
        var position = textLine.Start + col;

        var root = await document.GetSyntaxRootAsync();
        var model = await document.GetSemanticModelAsync();
        if (root is null || model is null)
            return new SymbolInfoResult { Error = "Could not get semantic model for this document." };

        var token = root.FindToken(position);
        var node = token.Parent;
        var declared = node is not null ? model.GetDeclaredSymbol(node) : null;
        var symInfo = node is not null ? model.GetSymbolInfo(node) : default;
        var typeInfo = node is not null ? model.GetTypeInfo(node) : default;
        var symbol = declared ?? symInfo.Symbol ?? symInfo.CandidateSymbols.FirstOrDefault();

        if (symbol is null)
            return new SymbolInfoResult
            {
                FilePath = filePath,
                Line = line,
                Column = column,
                TokenText = token.Text,
                Info = "No symbol resolved at this position.",
                InferredType = typeInfo.Type?.ToDisplayString(),
            };

        var defLoc = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return new SymbolInfoResult
        {
            FilePath = filePath,
            Line = line,
            Column = column,
            TokenText = token.Text,
            Symbol = symbol.ToDisplayString(),
            Kind = symbol.Kind.ToString(),
            ContainingType = symbol.ContainingType?.ToDisplayString(),
            ContainingNs = symbol.ContainingNamespace?.ToDisplayString(),
            Accessibility = symbol.DeclaredAccessibility.ToString(),
            IsStatic = symbol.IsStatic,
            InferredType = typeInfo.Type?.ToDisplayString(),
            XmlDoc = symbol.GetDocumentationCommentXml()?.Trim() is { Length: > 0 } d ? d : null,
            DefinedAt = defLoc is null
                ? null
                : new SymbolLocation(defLoc.SourceTree?.FilePath, defLoc.GetLineSpan().StartLinePosition.Line + 1),
        };
    }
}
