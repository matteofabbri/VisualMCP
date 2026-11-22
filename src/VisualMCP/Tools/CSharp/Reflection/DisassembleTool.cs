using System.ComponentModel;
using ModelContextProtocol.Server;
using Snitch.Languages.CSharp.Reflection;

namespace VisualMCP.Tools.CSharp.Reflection;

[McpServerToolType]
public static class DisassembleTool
{
    [McpServerTool(Name = "disassemble"), Description(
        "The IL view of a compiled .NET assembly: each method body decoded into instructions, with tokens " +
        "resolved against the metadata ('call System.String::Concat', 'ldstr \"…\"'). Filter by typeName and/or " +
        "methodName, or read the first maxMethods. Read-only — nothing is executed and no Roslyn is involved, and " +
        "no decompiler is involved either: the C# of a binary comes from REA.")]
    public static object Disassemble(
        IDisassemblyService disassembly,
        [Description("Path to the .dll/.exe.")] string assemblyPath,
        [Description("Only this type (full or simple name).")] string? typeName = null,
        [Description("Only this method name. Needs typeName when the name is common.")] string? methodName = null,
        [Description("Maximum method bodies to return (default 50, max 500).")] int maxMethods = 50)
        => disassembly.Disassemble(assemblyPath, typeName, methodName, maxMethods);
}
