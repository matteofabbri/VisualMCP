namespace Snitch.Planning;

/// <summary>
/// A board file that cannot be read as what it is: no frontmatter, a card without an id, a value that
/// is not a value. The folder skips the file, keeps the rest of the board, and reports it in the result.
/// </summary>
internal sealed class BoardFileException(string message) : IOException(message);
