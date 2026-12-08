//
//  LoopbackCallback.cs
//  PleyCompanion (Réseau d'entreprise)
//
//  The address the browser comes back to after « Se connecter à mon serveur » (RFC 8252, section 7.3): a tiny web server
//  on this PC's loopback only (127.0.0.1, never the network), on a port Windows picks, that lives for one sign-in.
//  A plain TcpListener, not HttpListener: no URL reservation, no administrator rights, nothing to install. It reads one
//  request line, answers a short page in French, and hands the query to GatewaySignIn. Any request that is not the
//  answer to this sign-in (another path, another state) gets a 404 and the wait goes on.
//

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace OpenClicky.Core.Network;

public sealed class LoopbackCallback : IDisposable
{
    private const int MaxRequestBytes = 16 * 1024;
    private readonly TcpListener listener;
    private int disposed;

    private LoopbackCallback(TcpListener listener, int port)
    {
        this.listener = listener;
        RedirectUri = new Uri($"http://127.0.0.1:{port}{GatewaySignIn.CallbackPath}");
    }

    /// <summary>http://127.0.0.1:{port}/callback, the redirect address sent to the server.</summary>
    public Uri RedirectUri { get; }

    /// <summary>Listens on 127.0.0.1, on a free port Windows picks.</summary>
    public static LoopbackCallback Start()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(4);
        return new LoopbackCallback(listener, ((IPEndPoint)listener.LocalEndpoint).Port);
    }

    /// <summary>The page the browser shows, and whether the wait is over.</summary>
    public sealed record Answer(bool Done, bool Succeeded, string Message);

    /// <summary>
    /// Waits for the browser's answer: `judge` reads each /callback query and returns null to keep waiting (not for this
    /// sign-in), or the page to show and whether the wait is over. Returns the query that ended it.
    /// </summary>
    public async Task<string> WaitAsync(Func<string, Answer?> judge, CancellationToken cancellationToken)
    {
        var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(() => result.TrySetCanceled(cancellationToken));
        _ = AcceptLoopAsync(judge, result, cancellationToken);
        return await result.Task.ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(Func<string, Answer?> judge, TaskCompletionSource<string> result, CancellationToken cancellationToken)
    {
        while (!result.Task.IsCompleted)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
                result.TrySetCanceled(cancellationToken.IsCancellationRequested ? cancellationToken : CancellationToken.None);
                return;
            }
            // Each connection on its own: a browser that opens one ahead of time and sends nothing never blocks the real answer.
            _ = ServeAsync(client, judge, result, cancellationToken);
        }
    }

    private static async Task ServeAsync(TcpClient client, Func<string, Answer?> judge, TaskCompletionSource<string> result,
                                         CancellationToken cancellationToken)
    {
        using var _ = client;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(10));
            var stream = client.GetStream();
            var target = await ReadRequestTargetAsync(stream, limit.Token).ConfigureAwait(false);
            if (target is null)
            {
                await WriteAsync(stream, 400, Page(false, "Demande non reconnue."), limit.Token).ConfigureAwait(false);
                return;
            }
            var question = target.IndexOf('?');
            var path = question < 0 ? target : target[..question];
            var query = question < 0 ? "" : target[(question + 1)..];
            var answer = path == GatewaySignIn.CallbackPath && !result.Task.IsCompleted ? judge(query) : null;
            if (answer is null)
            {
                await WriteAsync(stream, 404, Page(false, "Cette page n’attend rien. Revenez à PleyCompanion."), limit.Token).ConfigureAwait(false);
                return;
            }
            await WriteAsync(stream, 200, Page(answer.Succeeded, answer.Message), limit.Token).ConfigureAwait(false);
            if (answer.Done) result.TrySetResult(query);
        }
        // A connection that breaks or stays silent is dropped; the wait goes on. Nothing here may end the app (fire and forget).
        catch (Exception error) when (error is not OutOfMemoryException)
        {
        }
    }

    /// <summary>The target of a « GET target HTTP/1.x » request line, or null for anything else or a request too long.</summary>
    public static async Task<string?> ReadRequestTargetAsync(Stream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxRequestBytes];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
            if (Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
        }
        return ParseRequestLine(Encoding.ASCII.GetString(buffer, 0, total));
    }

    public static string? ParseRequestLine(string head)
    {
        var end = head.IndexOf("\r\n", StringComparison.Ordinal);
        if (end < 0) return null;
        var parts = head[..end].Split(' ');
        if (parts.Length != 3 || parts[0] != "GET" || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal) || !parts[1].StartsWith('/')) return null;
        return parts[1];
    }

    private static async Task WriteAsync(Stream stream, int status, string html, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(html);
        var reason = status switch { 200 => "OK", 404 => "Not Found", _ => "Bad Request" };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\n"
                 + "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\n"
                 + "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The page shown in the browser, graphite and violet, in French. The message is escaped.</summary>
    public static string Page(bool succeeded, string message)
    {
        var title = succeeded ? "Connexion réussie" : "Connexion non aboutie";
        var mark = succeeded ? "✓" : "!";
        return "<!DOCTYPE html><html lang=\"fr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">"
             + $"<title>PleyCompanion · {title}</title><style>"
             + "body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#16161c;color:#ececf1;"
             + "font-family:'Segoe UI Variable','Segoe UI',system-ui,sans-serif}"
             + "main{max-width:28rem;padding:2rem 2.25rem;border-radius:16px;background:#1f1f27;border:1px solid #2e2e3a;text-align:center}"
             + ".m{width:3rem;height:3rem;margin:0 auto 1rem;border-radius:50%;display:flex;align-items:center;justify-content:center;"
             + "font-size:1.5rem;background:#7c5cff;color:#fff}h1{font-size:1.25rem;margin:0 0 .5rem}p{margin:0;color:#b4b4c2;line-height:1.5}"
             + "</style></head><body><main>"
             + $"<div class=\"m\">{mark}</div><h1>{title}</h1><p>{WebUtility.HtmlEncode(message)}</p>"
             + "</main></body></html>";
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        listener.Stop();
    }
}
