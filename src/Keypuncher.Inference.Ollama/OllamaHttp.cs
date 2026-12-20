using System.Net.Sockets;

namespace Keypuncher.Inference.Ollama;

/// <summary>
/// The HTTP client every talk with Ollama goes through. On Android a plain <c>new HttpClient()</c> uses Android's own
/// handler, whose reads do not stop when the call is cancelled: on 2026-12-20 the phone waited more than three hours
/// for an answer Ollama had sent in 3.5 s (the end of it was lost on Wi-Fi, and the connection stayed half open), and
/// the 90 s limit never fired. .NET's own handler stops a read when asked, and the connection here sends TCP
/// keep-alives, so a peer that has gone away is found out in well under a minute instead of never.
/// </summary>
public static class OllamaHttp
{
    /// <summary>How long connecting may take. The desktop is on the same network, so anything longer is a wrong
    /// address or a firewall.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Seconds a connection may be silent before the first keep-alive goes out, and between the ones after;
    /// after <see cref="KeepAliveTries"/> unanswered the connection is dropped.</summary>
    public const int KeepAliveSeconds = 15, KeepAliveGapSeconds = 5, KeepAliveTries = 3;

    /// <param name="baseUri">Where Ollama listens.</param>
    /// <param name="timeout">The client's own limit on a whole call.</param>
    public static HttpClient Create(Uri baseUri, TimeSpan timeout) =>
        new(Handler()) { BaseAddress = baseUri, Timeout = timeout };

    /// <summary>A handler with a short connect limit and keep-alives on every connection.</summary>
    public static SocketsHttpHandler Handler() => new()
    {
        ConnectTimeout = ConnectTimeout,
        // A connection Wi-Fi has quietly lost is not used for the next call.
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
        ConnectCallback = async (context, ct) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                KeepAlive(socket);
                await socket.ConnectAsync(context.DnsEndPoint, ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    private static void KeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, KeepAliveSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, KeepAliveGapSeconds);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, KeepAliveTries);
        }
        catch (Exception e) when (e is SocketException or PlatformNotSupportedException)
        {
            // Without keep-alives the time limits still hold; they just find a dead peer later.
        }
    }
}
