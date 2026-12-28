using System.Net.Security;
using System.Net.Sockets;
using System.Text;

namespace VisualMCP.Execution;

/// <summary>
/// The HTTP client of a plan. It accepts the self-signed certificates of local development, and sends
/// <c>*.localhost</c> names to this machine even where the system does not resolve them.
/// </summary>
internal static class PlanHttp
{
    private static readonly HttpClient Following = Create(followRedirects: true);
    private static readonly HttpClient Direct = Create(followRedirects: false);

    public static bool IsThisMachine(string host) =>
        host is "127.0.0.1" or "::1" or "[::1]"
        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the URL answers with a status below 500.</summary>
    public static async Task<bool> AnswersAsync(string url, CancellationToken ct)
    {
        try
        {
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
            attempt.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await Direct.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, attempt.Token).ConfigureAwait(false);
            return (int)response.StatusCode < 500;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    public static async Task<(int Status, string? ContentType, string? Location, string Body)> SendAsync(PlanStep step, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(new HttpMethod(step.Method), step.Url);
        if (step.Body is not null)
        {
            var text = step.Body.TrimStart();
            request.Content = new StringContent(
                step.Body, Encoding.UTF8, text.StartsWith('{') || text.StartsWith('[') ? "application/json" : "text/plain");
        }

        foreach (var (name, value) in step.Headers)
        {
            if (request.Headers.TryAddWithoutValidation(name, value) || request.Content is null)
                continue;

            request.Content.Headers.Remove(name); // Content-Type given by the caller wins over the guess above
            request.Content.Headers.TryAddWithoutValidation(name, value);
        }

        // A step that expects a redirect wants to see it, not where it leads.
        var client = step.ExpectStatus is >= 300 and < 400 ? Direct : Following;
        using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
        return (
            (int)response.StatusCode,
            response.Content.Headers.ContentType?.ToString(),
            response.Headers.Location?.ToString(),
            await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
    }

    private static HttpClient Create(bool followRedirects) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = followRedirects,
        UseCookies = false,
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = (_, _, _, _) => true },
        ConnectCallback = async (context, ct) =>
        {
            if (IsThisMachine(context.DnsEndPoint.Host))
                return new NetworkStream(await PlanLoopback.ConnectAsync(context.DnsEndPoint.Port, ct).ConfigureAwait(false), ownsSocket: true);

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(context.DnsEndPoint, ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    })
    {
        Timeout = Timeout.InfiniteTimeSpan, // the step's own timeout is the limit
    };
}
