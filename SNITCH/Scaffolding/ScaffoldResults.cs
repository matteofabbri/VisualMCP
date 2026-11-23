namespace Snitch.Scaffolding;

/// <summary>One answer of the scaffold family: the licence catalogue, or a file it wrote.</summary>
public abstract record ScaffoldResult
{
    public string? Error { get; init; }
    public string? Note { get; init; }
}

/// <summary>A refusal: the directory does not exist, the licence is unknown, the file is already there.</summary>
public sealed record ScaffoldFailure : ScaffoldResult;

public sealed record LicenseCatalogueResult : ScaffoldResult
{
    public int? Count { get; init; }
    public List<LicenseInfo>? Licenses { get; init; }
}

public sealed record LicenseWriteResult : ScaffoldResult
{
    public string? License { get; init; }
    public string? Name { get; init; }
    public string? Spdx { get; init; }
    public string? Family { get; init; }
    public string? Holder { get; init; }
    public string? Year { get; init; }
    public string? Path { get; init; }
    public bool? Written { get; init; }
}

public sealed record ContributingResult : ScaffoldResult
{
    public string? Path { get; init; }
    public bool? IncludeCla { get; init; }
    public bool? Written { get; init; }
}

public sealed record CiWorkflowResult : ScaffoldResult
{
    public string? Path { get; init; }
    public string? WorkflowType { get; init; }
    public string? Project { get; init; }
    public bool? Written { get; init; }
}
