using System.Net.Sockets;

namespace VisualMCP.Execution;

/// <summary>When a service or a container counts as ready. Every condition that is set must hold.</summary>
/// <param name="Url">Answers with a status below 500.</param>
/// <param name="Port">Accepts TCP connections on this machine.</param>
/// <param name="Text">Appears in the output.</param>
public sealed record PlanReadiness(string? Url, int? Port, string? Text)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);

    public bool IsEmpty => Url is null && Port is null && Text is null;

    /// <summary>
    /// Something that already answers on the ready port would make a service look ready before it started, and the
    /// plan would then test the wrong program.
    /// </summary>
    public async Task<string?> AlreadyTakenAsync(CancellationToken ct)
    {
        var port = Port ?? (Uri.TryCreate(Url, UriKind.Absolute, out var url) && PlanHttp.IsThisMachine(url.Host) ? url.Port : null);
        return port is { } taken && await AcceptsAsync(taken, ct).ConfigureAwait(false)
            ? $"port {taken} is already in use by another program: use a free one, or stop that program."
            : null;
    }

    /// <summary>Polls until every condition holds; returns why it gave up, or null when ready.</summary>
    /// <param name="problem">Says when waiting is pointless — the process has exited, for example.</param>
    public async Task<string?> WaitAsync(
        Func<Task<string>> output, Func<string?> problem, TimeSpan timeout, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            while (true)
            {
                if (problem() is { } reason)
                    return reason;

                if ((Port is null || await AcceptsAsync(Port.Value, deadline.Token).ConfigureAwait(false))
                    && (Url is null || await PlanHttp.AnswersAsync(Url, deadline.Token).ConfigureAwait(false))
                    && (Text is null || (await output().ConfigureAwait(false)).Contains(Text, StringComparison.OrdinalIgnoreCase)))
                {
                    return null;
                }

                await Task.Delay(Interval, deadline.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return $"not ready after {timeout.TotalSeconds:0}s";
        }
    }

    private static async Task<bool> AcceptsAsync(int port, CancellationToken ct)
    {
        try
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(TimeSpan.FromSeconds(1));
            using var connection = await PlanLoopback.ConnectAsync(port, attempt.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
