namespace VisualMCP.Execution;

/// <summary>
/// Remembers the run_command calls of the current streak: calls that each started shortly after the
/// previous one ended. One call on its own is fine; three in a row with nothing longer than the gap
/// between them usually means the steps were known up front and one run_plan would have done them.
/// The note it returns is advice only — it never changes what runs.
/// </summary>
public sealed class RunCommandHistory
{
    /// <summary>The process-wide history: one server process serves one workspace and one agent.</summary>
    public static RunCommandHistory Shared { get; } = new();

    /// <summary>How many calls in a row make a streak worth a note.</summary>
    public const int StreakThreshold = 2;

    readonly object _gate = new();
    readonly List<(DateTimeOffset Ended, string Summary)> _streak = [];
    readonly TimeSpan _gap;

    public RunCommandHistory(TimeSpan? gap = null) => _gap = gap ?? TimeSpan.FromMinutes(2);

    /// <summary>Records one finished call and returns the streak note, or null while there is no streak.</summary>
    public string? Record(string command, DateTimeOffset started, DateTimeOffset ended)
    {
        lock (_gate)
        {
            if (_streak.Count > 0 && started - _streak[^1].Ended > _gap)
                _streak.Clear();

            _streak.Add((ended, Summarize(command)));
            if (_streak.Count < StreakThreshold)
                return null;

            return $"This is run_command #{_streak.Count} in a row, each started within " +
                   $"{_gap.TotalSeconds:0}s of the previous one ({string.Join(" | ", _streak.Select(s => s.Summary))}). " +
                   "If the next steps are already known, send them as ONE run_plan — independent steps run " +
                   "concurrently and it waits for all of them — instead of one run_command each.";
        }
    }

    static string Summarize(string command)
    {
        var first = command.Trim().Split('\n', 2)[0].Trim();
        return first.Length <= 60 ? first : first[..57] + "...";
    }
}
