namespace Snitch.Planning;

/// <summary>
/// Moves a board that an older build kept in the store — <c>.visualMCP/board/</c> — into the project's
/// board folder. It runs while the caller holds the project folder's lock, and takes the old folder's
/// lock too, so a server still on the older build is not writing meanwhile.
/// </summary>
/// <remarks>
/// Each part (the import marker, the cards, the notes, the manifest) is renamed whole, and only where the
/// project folder has no such part. A move that stops half-way is therefore finished by the next session,
/// and nothing is ever overwritten: a second board that turns up later stays where it is and is reported.
/// </remarks>
internal static class StoreBoardMove
{
    public static async Task RunAsync(BoardFolder old, BoardFolder target)
    {
        // The marker says "start the import over", so it never lands on a folder that has a board already.
        var marker = File.Exists(old.ImportMarker) && !File.Exists(target.ImportMarker) && !target.HoldsAnything();
        var cards = CanMove(old.CardsDirectory, target.CardsDirectory);
        var notes = CanMove(old.NotesDirectory, target.NotesDirectory);
        var manifest = File.Exists(old.ManifestPath) && !File.Exists(target.ManifestPath);
        if (!marker && !cards && !notes && !manifest) return;

        await using (await old.TakeLockAsync().ConfigureAwait(false))
        {
            // The marker goes first: without it a half-imported board would look whole in its new place.
            if (marker) File.Move(old.ImportMarker, target.ImportMarker);
            if (cards) MoveDirectory(old.CardsDirectory, target.CardsDirectory);
            if (notes) MoveDirectory(old.NotesDirectory, target.NotesDirectory);
            if (manifest) File.Move(old.ManifestPath, target.ManifestPath);
        }

        if (!old.HoldsAnything()) old.RemoveEmpty();
    }

    private static bool CanMove(string from, string to) => HasEntries(from) && !HasEntries(to);

    private static bool HasEntries(string directory) =>
        Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any();

    private static void MoveDirectory(string from, string to)
    {
        if (Directory.Exists(to)) Directory.Delete(to);
        Directory.Move(from, to);
    }
}
