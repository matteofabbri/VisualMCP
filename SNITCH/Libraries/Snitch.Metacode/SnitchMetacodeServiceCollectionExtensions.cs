using Snitch.Metacode.Coding;
using Snitch.Metacode.Indexing;
using Snitch.Metacode.Symbols;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers Snitch.Metacode: the translator itself (a singleton — it holds only the frontend list),
/// the package-inspection composite, the symbol index and the solution's metacode index with its write
/// side.
/// </summary>
/// <remarks>
/// Decompilation is deliberately absent. Binary and .NET decompilation belong to REA, the MCP server
/// the <c>visualmcp</c> skill depends on; this library translates the sources of the solution (every
/// language it has a frontend for) into the metacode model and writes a tree back into the solution.
/// </remarks>
public static class SnitchMetacodeServiceCollectionExtensions
{
    public static IServiceCollection AddSnitchMetacode(this IServiceCollection services)
    {
        services.AddSingleton(Snitch.Metacode.MetacodeTranslator.Default);

        // The "locate the package, then inspect its public API" composite: metadata only.
        services.AddSingleton<Snitch.Metacode.Inspection.IPackageInspectionService,
                              Snitch.Metacode.Inspection.PackageInspectionService>();

        // The symbol index — where a member is declared, where and how it is used, who uses it — as a
        // persisted index over .visualMCP/metacode.db. It resolves the active workspace and the
        // database path from the services AddSnitch() registers.
        services.AddSingleton<ISymbolIndexService, SymbolIndexService>();

        // The solution's metacode: generated when the solution opens, kept in step with the files that
        // change, and the source of the cyclomatic-complexity report and of the C# code generator.
        services.AddSingleton<IMetacodeIndexService, MetacodeIndexService>();

        // The write side of the model: take a tree back into the solution (rewrite a declaration, add a
        // member) through the compiler-gated file writer.
        services.AddSingleton<IMetacodeCodingService, MetacodeCodingService>();

        return services;
    }
}
