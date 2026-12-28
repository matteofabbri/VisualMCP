using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Snitch.Planning;

/// <summary>
/// The text format of the board folder. A card and a note are Markdown files with a small frontmatter
/// block — <c>key: value</c>, one per line, between two <c>---</c> lines — followed by the body: a
/// card's description, a note's text. What the service keeps beside the body (the comments of a card,
/// its history, the superseded versions of a note) sits after it, each part behind its own marker line,
/// so the body is exactly what was given and a person can edit it without touching the service's parts.
/// </summary>
/// <remarks>
/// <para>
/// A value is written bare when it reads back as itself and JSON-quoted when it would not (empty, or
/// starting with a quote, a bracket, a brace or a hash). A list is always JSON. Timestamps are the
/// round-trip format, UTC. Reading is lenient where it costs nothing — a list may be a comma-separated
/// string, an unknown frontmatter key is kept and written back — and strict only about what identifies
/// the entry: a card without a positive id and a title is not a card.
/// </para>
/// <para>
/// The two marker lines are reserved: a body that contains one of them as a whole line is refused,
/// because reading would take it for the start of the service's parts.
/// </para>
/// </remarks>
internal static class BoardText
{
    /// <summary>The line the comments of a card start after.</summary>
    public const string CommentsMarker = "<!-- visualmcp:comments -->";

    /// <summary>The line the history starts after: a card's field changes, a note's superseded versions.</summary>
    public const string HistoryMarker = "<!-- visualmcp:history -->";

    private const string Fence = "---";
    private const string Separator = " · ";

    private static readonly string[] CardKeys =
        ["id", "title", "status", "priority", "labels", "assignee", "position", "created", "updated"];

    private static readonly string[] NoteKeys =
        ["topic", "kind", "labels", "pinned", "source", "version", "updated", "forgotten"];

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary><c>### id · author · time</c>, the author being absent for a comment that has none.</summary>
    private static readonly Regex CommentHeading = new(
        @"^### (?<id>\d+)(?: · (?<author>.*))? · (?<at>\d{4}-\d{2}-\d{2}T\S+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // ── file names ───────────────────────────────────────────────────────────

    /// <summary>A card's file: its id first, so the folder sorts like the board, then the title as a slug.</summary>
    public static string CardFileName(int id, string title) => $"{id}-{Slug(title)}.md";

    /// <summary>A note's file: its topic, which is a slug already.</summary>
    public static string NoteFileName(string topic) => topic + ".md";

    /// <summary>Lowercase ASCII letters and digits, everything else a dash: a file-name-safe echo of a title.</summary>
    public static string Slug(string text)
    {
        var builder = new StringBuilder(text.Length);
        var dash = false;

        foreach (var character in text.Trim())
        {
            var keep = character is >= 'a' and <= 'z' or >= '0' and <= '9'
                || character is >= 'A' and <= 'Z';
            if (keep)
            {
                if (dash && builder.Length > 0) builder.Append('-');
                dash = false;
                builder.Append(char.ToLowerInvariant(character));
            }
            else
            {
                dash = true;
            }
        }

        var slug = builder.ToString().TrimEnd('-');
        return slug.Length > 48 ? slug[..48].TrimEnd('-') : slug.Length == 0 ? "card" : slug;
    }

    // ── cards ────────────────────────────────────────────────────────────────

    /// <param name="path">
    /// The file's full path, recorded on the entry so a save can find it again; <paramref name="file"/>
    /// is only the name the messages use.
    /// </param>
    public static CardEntry ReadCard(string text, string file, DateTimeOffset fallbackTime, string? path = null)
    {
        var document = Parse(text, file, CardKeys);
        var reader = new Reader(document.Fields, file);
        var id = reader.Int("id");
        var title = reader.Scalar("title");

        if (id is null || id < 1) throw new BoardFileException($"{file}: a card needs a positive 'id' in its frontmatter.");
        if (string.IsNullOrWhiteSpace(title)) throw new BoardFileException($"{file}: a card needs a 'title' in its frontmatter.");

        var (body, comments, history) = Sections(document.Lines);
        var card = new CardEntry
        {
            Id = id.Value,
            Title = title,
            Description = Body(body),
            Status = reader.Scalar("status") ?? "backlog",
            Priority = reader.Scalar("priority") ?? "medium",
            Labels = reader.List("labels"),
            Assignee = reader.Scalar("assignee"),
            Position = reader.Int("position") ?? 0,
            CreatedAt = reader.Time("created", fallbackTime),
            UpdatedAt = reader.Time("updated", fallbackTime),
            Extra = document.Extra,
            Comments = Comments(comments, file),
            History = History(history),
            File = path ?? file,
        };

        card.Text = WriteCard(card);
        return card;
    }

    public static string WriteCard(CardEntry card)
    {
        var builder = new StringBuilder();
        Line(builder, Fence);
        Line(builder, "id: " + card.Id);
        Line(builder, "title: " + Scalar(card.Title));
        Line(builder, "status: " + Scalar(card.Status));
        Line(builder, "priority: " + Scalar(card.Priority));
        if (card.Labels.Count > 0) Line(builder, "labels: " + List(card.Labels));
        if (card.Assignee is not null) Line(builder, "assignee: " + Scalar(card.Assignee));
        Line(builder, "position: " + card.Position);
        Line(builder, "created: " + card.CreatedAt.ToString("O"));
        Line(builder, "updated: " + card.UpdatedAt.ToString("O"));
        foreach (var line in card.Extra) Line(builder, line);
        Line(builder, Fence);

        if (!string.IsNullOrEmpty(card.Description))
        {
            Reserve(card.Description, "the description of card " + card.Id);
            Line(builder, Normalize(card.Description));
        }

        if (card.Comments.Count > 0)
        {
            Line(builder, CommentsMarker);
            foreach (var comment in card.Comments)
            {
                Reserve(comment.Body, $"comment {comment.Id} of card {card.Id}");
                Line(builder, comment.Author is null
                    ? $"### {comment.Id}{Separator}{comment.At:O}"
                    : $"### {comment.Id}{Separator}{comment.Author}{Separator}{comment.At:O}");
                Line(builder, Normalize(comment.Body));
                Line(builder);
            }
        }

        if (card.History.Count > 0)
        {
            Line(builder, HistoryMarker);
            foreach (var entry in card.History)
                Line(builder, $"- {entry.At:O}{Separator}{entry.Field}{Separator}{Json(entry.From)} → {Json(entry.To)}");
        }

        return builder.ToString();
    }

    // ── notes ────────────────────────────────────────────────────────────────

    /// <param name="path">The file's full path, as <see cref="ReadCard"/> records it.</param>
    public static NoteEntry ReadNote(string text, string file, DateTimeOffset fallbackTime, string? path = null)
    {
        var document = Parse(text, file, NoteKeys);
        var reader = new Reader(document.Fields, file);
        var (body, _, history) = Sections(document.Lines);
        var note = new NoteEntry
        {
            Topic = reader.Scalar("topic") ?? Path.GetFileNameWithoutExtension(file),
            Kind = reader.Scalar("kind") ?? "fact",
            Labels = reader.List("labels"),
            Pinned = reader.Flag("pinned"),
            Source = reader.Scalar("source"),
            Version = Math.Max(1, reader.Int("version") ?? 1),
            UpdatedAt = reader.Time("updated", fallbackTime),
            Forgotten = reader.Flag("forgotten"),
            Body = Body(body) ?? string.Empty,
            Extra = document.Extra,
            History = Versions(history),
            File = path ?? file,
        };

        note.Text = WriteNote(note);
        return note;
    }

    public static string WriteNote(NoteEntry note)
    {
        var builder = new StringBuilder();
        Line(builder, Fence);
        Line(builder, "topic: " + Scalar(note.Topic));
        Line(builder, "kind: " + Scalar(note.Kind));
        if (note.Labels.Count > 0) Line(builder, "labels: " + List(note.Labels));
        if (note.Pinned) Line(builder, "pinned: true");
        if (note.Source is not null) Line(builder, "source: " + Scalar(note.Source));
        if (note.Version > 1) Line(builder, "version: " + note.Version);
        Line(builder, "updated: " + note.UpdatedAt.ToString("O"));
        if (note.Forgotten) Line(builder, "forgotten: true");
        foreach (var line in note.Extra) Line(builder, line);
        Line(builder, Fence);

        if (note.Body.Length > 0)
        {
            Reserve(note.Body, $"the note '{note.Topic}'");
            Line(builder, Normalize(note.Body));
        }

        if (note.History.Count > 0)
        {
            Line(builder, HistoryMarker);
            foreach (var version in note.History)
            {
                Line(builder,
                    $"## {version.Version}{Separator}{version.At:O}{Separator}{version.Kind}{Separator}" +
                    $"{List(version.Labels)}{Separator}{(version.Pinned ? "true" : "false")}{Separator}{Json(version.Source)}");
                Line(builder, Normalize(version.Body));
                Line(builder);
            }
        }

        return builder.ToString();
    }

    // ── reading ──────────────────────────────────────────────────────────────

    /// <summary>The frontmatter of one file and the lines that follow it.</summary>
    private sealed class Document
    {
        public Document(Dictionary<string, string> fields, List<string> extra, string[] lines)
        {
            Fields = fields;
            Extra = extra;
            Lines = lines;
        }

        public Dictionary<string, string> Fields { get; }
        public List<string> Extra { get; }
        public string[] Lines { get; }
    }

    private static Document Parse(string text, string file, string[] known)
    {
        var lines = Normalize(text).Split('\n');
        if (lines.Length == 0 || lines[0] != Fence)
            throw new BoardFileException($"{file}: the file does not start with a '---' frontmatter block.");

        var end = Array.IndexOf(lines, Fence, 1);
        if (end < 0) throw new BoardFileException($"{file}: the frontmatter block is never closed.");

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var extra = new List<string>();

        for (var index = 1; index < end; index++)
        {
            var line = lines[index];
            if (line.Length == 0 || line[0] == '#') continue;

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0) throw new BoardFileException($"{file}: '{line}' is not a 'key: value' line.");

            var key = line[..colon].Trim();
            if (known.Contains(key, StringComparer.Ordinal)) fields[key] = line[(colon + 1)..].Trim();
            else extra.Add(line);
        }

        return new Document(fields, extra, lines[(end + 1)..]);
    }

    /// <summary>The frontmatter values of one file, read by key; a malformed value names the file.</summary>
    private readonly struct Reader(Dictionary<string, string> fields, string file)
    {
        public string? Scalar(string key) => fields.TryGetValue(key, out var raw) ? Unquote(raw, file) : null;

        public int? Int(string key)
        {
            if (!fields.TryGetValue(key, out var raw)) return null;
            if (int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value)) return value;
            throw new BoardFileException($"{file}: '{key}: {raw}' is not a whole number.");
        }

        public bool Flag(string key) =>
            fields.TryGetValue(key, out var raw) && string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);

        public List<string> List(string key) => fields.TryGetValue(key, out var raw) ? ReadList(raw, file) : [];

        public DateTimeOffset Time(string key, DateTimeOffset fallback)
        {
            var raw = Scalar(key);
            return raw is not null && TryTime(raw) is { } value ? value : fallback;
        }
    }

    private static string Unquote(string raw, string file)
    {
        if (raw.Length == 0 || raw[0] != '"') return raw;

        try
        {
            return JsonSerializer.Deserialize<string>(raw) ?? string.Empty;
        }
        catch (JsonException exception)
        {
            throw new BoardFileException($"{file}: '{raw}' is not a quoted value ({exception.Message}).");
        }
    }

    private static List<string> ReadList(string raw, string file)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];

        raw = raw.Trim();
        if (raw[0] == '[')
        {
            try
            {
                return JsonSerializer.Deserialize<List<string>>(raw) ?? [];
            }
            catch (JsonException exception)
            {
                throw new BoardFileException($"{file}: '{raw}' is not a list ({exception.Message}).");
            }
        }

        // The spelling an older store used for labels: a comma-separated string.
        return raw.Trim('[', ']')
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item.Trim('"', '\''))
            .ToList();
    }

    private static DateTimeOffset? TryTime(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeUniversal, out var value)
            ? value
            : null;

    /// <summary>The lines after the frontmatter, in the three parts the markers separate.</summary>
    private static (List<string> Body, List<string> Comments, List<string> History) Sections(string[] lines)
    {
        var body = new List<string>();
        var comments = new List<string>();
        var history = new List<string>();
        var current = body;

        foreach (var line in lines)
        {
            if (line == CommentsMarker)
            {
                current = comments;
                continue;
            }

            if (line == HistoryMarker)
            {
                current = history;
                continue;
            }

            current.Add(line);
        }

        return (body, comments, history);
    }

    /// <summary>
    /// The body as it was given: the writer adds one newline between the body and what follows it, and
    /// this takes exactly that one back — a body that ends with a newline keeps it.
    /// </summary>
    private static string? Body(List<string> lines)
    {
        var body = string.Join('\n', lines);
        if (body.EndsWith('\n')) body = body[..^1];
        return body.Length == 0 ? null : body;
    }

    private static List<CommentEntry> Comments(List<string> lines, string file)
    {
        var comments = new List<CommentEntry>();
        CommentEntry? current = null;
        var body = new StringBuilder();

        void Flush()
        {
            if (current is null) return;
            comments.Add(current with { Body = body.ToString().TrimEnd('\n') });
        }

        foreach (var line in lines)
        {
            var match = CommentHeading.Match(line);
            if (!match.Success)
            {
                if (current is not null) body.Append(line).Append('\n');
                continue;
            }

            Flush();
            body.Clear();
            var author = match.Groups["author"];
            current = new CommentEntry(
                int.Parse(match.Groups["id"].Value, CultureInfo.InvariantCulture),
                author.Success && author.Length > 0 ? author.Value : null,
                string.Empty,
                TryTime(match.Groups["at"].Value) ?? DateTimeOffset.UnixEpoch);
        }

        Flush();
        return comments;
    }

    private static List<HistoryEntry> History(List<string> lines)
    {
        var entries = new List<HistoryEntry>();

        // A line that is not an entry is a person's note under the history: read past it.
        foreach (var line in lines)
            if (ReadHistory(line) is { } entry) entries.Add(entry);

        return entries;
    }

    /// <summary><c>- time · field · from → to</c>, the two values JSON strings or <c>null</c>.</summary>
    private static HistoryEntry? ReadHistory(string line)
    {
        if (!line.StartsWith("- ", StringComparison.Ordinal)) return null;

        var rest = line[2..];
        var atEnd = rest.IndexOf(Separator, StringComparison.Ordinal);
        if (atEnd < 0 || TryTime(rest[..atEnd]) is not { } at) return null;

        var fieldEnd = rest.IndexOf(Separator, atEnd + Separator.Length, StringComparison.Ordinal);
        if (fieldEnd < 0) return null;

        var tail = rest[(fieldEnd + Separator.Length)..];
        if (!TryValue(tail, out var from, out var used)) return null;
        tail = tail[used..];
        if (!tail.StartsWith(" → ", StringComparison.Ordinal) || !TryValue(tail[3..], out var to, out _)) return null;

        return new HistoryEntry(rest[(atEnd + Separator.Length)..fieldEnd], from, to, at);
    }

    /// <summary>A JSON string or the literal <c>null</c> at the start of <paramref name="text"/>.</summary>
    private static bool TryValue(string text, out string? value, out int used)
    {
        value = null;
        if (text.StartsWith("null", StringComparison.Ordinal) && (text.Length == 4 || text[4] == ' '))
        {
            used = 4;
            return true;
        }

        for (var index = 1; index < text.Length; index++)
        {
            if (text[index] == '\\')
            {
                index++;
                continue;
            }

            if (text[index] != '"') continue;

            try
            {
                value = JsonSerializer.Deserialize<string>(text[..(index + 1)]);
            }
            catch (JsonException)
            {
                used = 0;
                return false;
            }

            used = index + 1;
            return value is not null;
        }

        used = 0;
        return false;
    }

    private static List<NoteVersion> Versions(List<string> lines)
    {
        var versions = new List<NoteVersion>();
        NoteVersion? current = null;
        var body = new StringBuilder();

        void Flush()
        {
            if (current is null) return;
            versions.Add(current with { Body = body.ToString().TrimEnd('\n') });
        }

        foreach (var line in lines)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var parts = line[3..].Split(Separator, 6, StringSplitOptions.None);
                if (parts.Length == 6
                    && int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                    && TryTime(parts[1]) is { } at)
                {
                    Flush();
                    body.Clear();
                    current = new NoteVersion(
                        number,
                        string.Empty,
                        parts[2],
                        ReadList(parts[3], "a superseded version"),
                        parts[4] == "true",
                        parts[5] == "null" ? null : Unquote(parts[5], "a superseded version"),
                        at);
                    continue;
                }
            }

            if (current is not null) body.Append(line).Append('\n');
        }

        Flush();
        return versions;
    }

    // ── writing ──────────────────────────────────────────────────────────────

    /// <summary>One line of a file, ended by a line feed on every platform: the format does not follow the machine.</summary>
    private static void Line(StringBuilder builder, string text = "") => builder.Append(text).Append('\n');

    /// <summary>A frontmatter value: bare when it reads back as itself, JSON-quoted when it would not.</summary>
    private static string Scalar(string value)
    {
        // One line only: a line break in the frontmatter would end the block early.
        var text = value.Replace('\r', ' ').Replace('\n', ' ');
        if (text.Length == 0) return @"""";

        var bare = text[0] is not ('"' or '[' or '{' or '#') && text == text.Trim();
        return bare ? text : JsonSerializer.Serialize(text, Relaxed);
    }

    private static string List(IReadOnlyList<string> items) => JsonSerializer.Serialize(items, Relaxed);

    private static string Json(string? value) => value is null ? "null" : JsonSerializer.Serialize(value, Relaxed);

    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>The marker lines belong to the format: a body that holds one as a whole line cannot be written.</summary>
    private static void Reserve(string body, string what)
    {
        foreach (var line in Normalize(body).Split('\n'))
        {
            if (line != CommentsMarker && line != HistoryMarker) continue;

            throw new BoardFileException($"Cannot write {what}: it contains the reserved line '{line}'.");
        }
    }
}
