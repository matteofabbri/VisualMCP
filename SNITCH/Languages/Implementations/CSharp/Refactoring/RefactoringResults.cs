namespace Snitch.Languages.CSharp.Refactoring;

/// <summary>
/// What a refactoring reports: the change it made (or would make), the diff, or the reason there is none.
/// Every refactoring shares this envelope — one preview/apply contract — and adds the fields its own
/// operation produces, so each tool still carries its own schema on the wire.
/// </summary>
public abstract record RefactoringResult
{
    public string? Error { get; init; }
    public string? Refactoring { get; init; }
    public string? Note { get; init; }
    public string? File { get; init; }
    public bool? DryRun { get; init; }
    public bool? Applied { get; init; }
    public string? Preview { get; init; }
}

/// <summary>The compiler gate's refusal: the errors the projected edit would add.</summary>
public sealed record RefactoringRefusal : RefactoringResult
{
    public IReadOnlyList<string>? Errors { get; init; }
}

/// <summary>The compiler error count before and after the projected edit.</summary>
public sealed record RefactoringCompilerCounts(int Before, int After);

/// <summary>What a function ↔ indexer conversion changed, per direction.</summary>
public sealed record IndexerConversionDetails(
    string? Method = null, int? CallSites = null, string? Getter = null, string? Setter = null);

/// <summary>A function ↔ indexer conversion: the gate's counts and the operation's own numbers.</summary>
public sealed record IndexerConversionResult : RefactoringResult
{
    public IndexerConversionDetails? Details { get; init; }
    public RefactoringCompilerCounts? CompilerErrors { get; init; }
}

/// <summary>What a safe delete of one file reports: what it declared, or the uses that keep it alive.</summary>
public sealed record SafeDeleteFileResult : RefactoringResult
{
    public bool? Deleted { get; init; }
    public List<string>? Declared { get; init; }
    public List<string>? Uses { get; init; }
    public string? Hint { get; init; }
}

/// <summary>What a safe delete of a folder reports: the documents it held, or why it was refused.</summary>
public sealed record SafeDeleteFolderResult : RefactoringResult
{
    public bool? Deleted { get; init; }
    public string? Folder { get; init; }
    public int? Files { get; init; }
    public List<string>? ForeignFiles { get; init; }
    public List<string>? Uses { get; init; }
    public string? Hint { get; init; }
}
