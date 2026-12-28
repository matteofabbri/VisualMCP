namespace Snitch.Planning;

/// <summary>What the board folder holds for one card or one note, beside the entry's own fields.</summary>
internal abstract class BoardEntry
{
    /// <summary>The file the entry was read from (its full path), null until it has been written once.</summary>
    public string? File { get; set; }

    /// <summary>
    /// The entry rendered as the folder writes it, at the moment it was read. A save compares the current
    /// rendering with this text: an entry whose model did not change is left alone, however its file was
    /// formatted by hand.
    /// </summary>
    public string? Text { get; set; }

    /// <summary>The frontmatter lines the format does not know, kept verbatim so a hand-added key survives a save.</summary>
    public List<string> Extra { get; set; } = [];
}

/// <summary>A comment on a card, kept in the card's own file after its description.</summary>
internal sealed record CommentEntry(int Id, string? Author, string Body, DateTimeOffset At);

/// <summary>One field change of a card, so its state is never a guess.</summary>
internal sealed record HistoryEntry(string Field, string? From, string? To, DateTimeOffset At);

/// <summary>
/// A superseded version of a note: kept in the note's file so a reversed decision stays readable instead
/// of being overwritten. <see cref="Version"/> is the number that version had in its topic.
/// </summary>
internal sealed record NoteVersion(
    int Version, string Body, string? Kind, List<string> Labels, bool Pinned, string? Source, DateTimeOffset At);

/// <summary>
/// One card as the board folder holds it: the fields, the description, and what the card's file keeps
/// beside them — its comments and its history. The service mutates these objects inside a session and
/// <c>SaveChanges</c> writes back the ones whose rendering changed.
/// </summary>
internal sealed class CardEntry : BoardEntry
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public List<string> Labels { get; set; } = [];
    public string? Assignee { get; set; }
    public int Position { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<CommentEntry> Comments { get; set; } = [];
    public List<HistoryEntry> History { get; set; } = [];
}

/// <summary>
/// One note as the board folder holds it. <see cref="Version"/> counts the versions of its topic (the
/// first is 1); <see cref="History"/> holds the superseded ones; <see cref="Forgotten"/> marks a topic
/// that was retired — its text moved into the history and nothing current left.
/// </summary>
internal sealed class NoteEntry : BoardEntry
{
    public string Topic { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Kind { get; set; } = "fact";
    public List<string> Labels { get; set; } = [];
    public bool Pinned { get; set; }
    public string? Source { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
    public bool Forgotten { get; set; }
    public List<NoteVersion> History { get; set; } = [];
}
