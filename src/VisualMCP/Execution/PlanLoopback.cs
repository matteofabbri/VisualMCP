using System.Net;
using System.Net.Sockets;

namespace VisualMCP.Execution;

/// <summary>
/// Connects to a port of this machine over IPv4 and IPv6 at once and keeps the first that answers. One after the
/// other is slow: Windows insists for two seconds on a closed port before it gives up.
/// </summary>
internal static class PlanLoopback
{
    public static async Task<Socket> ConnectAsync(int port, CancellationToken ct)
    {
        var attempts = new List<Task<Socket>> { ConnectAsync(IPAddress.Loopback, port, ct) };
        if (Socket.OSSupportsIPv6)
            attempts.Add(ConnectAsync(IPAddress.IPv6Loopback, port, ct));

        while (true)
        {
            var finished = await Task.WhenAny(attempts).ConfigureAwait(false);
            attempts.Remove(finished);
            if (finished.IsCompletedSuccessfully)
            {
                foreach (var late in attempts)
                    _ = late.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
                return finished.Result;
            }

            if (attempts.Count == 0)
                return await finished.ConfigureAwait(false); // the failure of the last one
            _ = finished.Exception;
        }
    }

    private static async Task<Socket> ConnectAsync(IPAddress address, int port, CancellationToken ct)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), ct).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
