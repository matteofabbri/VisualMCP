namespace Snitch.IO;

/// <summary>
/// One ranged read for <c>read_files</c>: a file and the 1-based lines to return. It is the batch
/// counterpart of <c>read_file(path, fromLine, toLine)</c>, so one call can read two ranges of the
/// same file (or of different files) instead of forcing a second round-trip on the same file.
/// </summary>
public sealed class ReadRange
{
    /// <summary>Absolute or relative path to the file.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>First line to read (1-based); omit to start at line 1.</summary>
    public int? FromLine { get; set; }

    /// <summary>Last line to read (1-based); omit to read to the end of the file.</summary>
    public int? ToLine { get; set; }
}
