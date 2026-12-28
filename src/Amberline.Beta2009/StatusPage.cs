using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// Who plays, for a program on this computer such as the owner's Discord bot: GET /host/status.json on 127.0.0.1, on a port of its own.
/// The port of the pages is shown to everybody by the web server in front of it, so this is not there. One request at a time, and whatever
/// goes wrong here stays here.
/// </summary>
internal sealed class StatusPage(int port, Func<ServerStatus> now)
{
    public const string Path = "/host/status.json";
    private const int MaxRequest = 8 * 1024;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions Names = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly TcpListener _listener = new(IPAddress.Loopback, port);
    private volatile bool _stopped;

    public void Start()
    {
        try { _listener.Start(16); }
        catch (SocketException error) { Log.Write("server", $"no status page, port {port} cannot be used: {error.Message}"); return; }
        _ = Task.Run(Accept);
        Log.Write("server", $"status at http://{_listener.LocalEndpoint}{Path}, for this computer only");
    }

    public void Stop()
    {
        _stopped = true;
        _listener.Stop();
    }

    private async Task Accept()
    {
        while (!_stopped)
        {
            try
            {
                using var client = await _listener.AcceptTcpClientAsync();
                using var patience = new CancellationTokenSource(Patience);
                await Serve(client.GetStream(), patience.Token);
            }
            catch (Exception) when (_stopped) { return; }
            catch (Exception error) when (error is IOException or OperationCanceledException) { } // the other side went away, or says nothing
            catch (Exception error)
            {
                Log.Write("server", $"status FAILED: {error.GetType().Name} {error.Message}");
                await Task.Delay(1000);
            }
        }
    }

    private async Task Serve(NetworkStream stream, CancellationToken patience)
    {
        var (buffer, read) = (new byte[MaxRequest], 0);
        while (buffer.AsSpan(0, read).IndexOf("\r\n\r\n"u8) < 0)
        {
            var more = read < buffer.Length ? await stream.ReadAsync(buffer.AsMemory(read), patience) : 0;
            if (more == 0) return;
            read += more;
        }
        var (status, body) = Answer(Encoding.Latin1.GetString(buffer, 0, read).Split("\r\n"));
        var head = $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes(head), .. body], patience);
    }

    private (string Status, byte[] Body) Answer(string[] lines)
    {
        // A web page open on this computer, or a web server set in front by mistake, asks under another name.
        var host = lines.FirstOrDefault(l => l.StartsWith("Host:", StringComparison.OrdinalIgnoreCase))?[5..].Trim() ?? "";
        if (host.Split(':')[0].ToLowerInvariant() is not ("127.0.0.1" or "localhost") || lines.Any(l => l.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase)))
            return ("403 Forbidden", "{}"u8.ToArray());
        if (lines[0].Split(' ') is not ["GET", var target, _] || target.Split('?')[0] != Path) return ("404 Not Found", "{}"u8.ToArray());
        return ("200 OK", JsonSerializer.SerializeToUtf8Bytes(now(), Names));
    }
}
