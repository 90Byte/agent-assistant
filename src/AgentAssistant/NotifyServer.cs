using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace AgentAssistant;

/// <summary>
/// A tiny HTTP server bound to 127.0.0.1 only.
///   GET  /health           -> {"ok":true,...}
///   POST /notify  (json)   -> add a notification
///   POST /clear   (json)   -> {"session":..} / {"id":..} / {} (all)
/// To block CSRF from web pages, POST requires Content-Type: application/json
/// (browsers must then send a preflight, and we never return CORS headers).
/// </summary>
public sealed class NotifyServer
{
    public delegate (int status, string json) Handler(string method, string path, string body);

    private readonly int _port;
    private readonly Handler _handler;
    private TcpListener? _listener;

    public NotifyServer(int port, Handler handler)
    {
        _port = port;
        _handler = handler;
    }

    public void Start()
    {
        _listener = new TcpListener(IPAddress.Loopback, _port);
        _listener.Start();
        _ = AcceptLoop(_listener);
    }

    public void Stop()
    {
        try { _listener?.Stop(); } catch { }
    }

    private async Task AcceptLoop(TcpListener listener)
    {
        while (true)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(); }
            catch { return; }
            _ = Task.Run(() => HandleClient(client));
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                client.SendTimeout = 3000;
                var stream = client.GetStream();

                // Read the headers
                var buf = new byte[8192];
                var ms = new MemoryStream();
                int headerEnd = -1;
                while (headerEnd < 0)
                {
                    int n = await ReadWithTimeout(stream, buf);
                    if (n <= 0) return;
                    ms.Write(buf, 0, n);
                    if (ms.Length > 64 * 1024) { await Write(stream, 431, "{\"ok\":false}"); return; }
                    headerEnd = IndexOf(ms.GetBuffer(), (int)ms.Length, "\r\n\r\n"u8);
                }

                var raw = ms.GetBuffer();
                var headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
                var lines = headerText.Split("\r\n");
                var reqLine = lines[0].Split(' ');
                if (reqLine.Length < 2) { await Write(stream, 400, "{\"ok\":false}"); return; }
                string method = reqLine[0].ToUpperInvariant();
                string path = reqLine[1].Split('?')[0];

                int contentLength = 0;
                string contentType = "";
                for (int i = 1; i < lines.Length; i++)
                {
                    int c = lines[i].IndexOf(':');
                    if (c <= 0) continue;
                    var key = lines[i][..c].Trim().ToLowerInvariant();
                    var val = lines[i][(c + 1)..].Trim();
                    if (key == "content-length") int.TryParse(val, out contentLength);
                    else if (key == "content-type") contentType = val.ToLowerInvariant();
                }
                if (contentLength < 0 || contentLength > 256 * 1024) { await Write(stream, 413, "{\"ok\":false}"); return; }

                var body = new MemoryStream();
                int already = (int)ms.Length - (headerEnd + 4);
                if (already > 0) body.Write(raw, headerEnd + 4, already);
                while (body.Length < contentLength)
                {
                    int n = await ReadWithTimeout(stream, buf);
                    if (n <= 0) break;
                    body.Write(buf, 0, n);
                }
                var bodyText = Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)Math.Min(body.Length, contentLength));

                if (method == "POST" && !contentType.StartsWith("application/json"))
                {
                    await Write(stream, 415, "{\"ok\":false,\"error\":\"content-type must be application/json\"}");
                    return;
                }

                var (status, json) = _handler(method, path, bodyText);
                await Write(stream, status, json);
            }
            catch
            {
            }
        }
    }

    private static async Task<int> ReadWithTimeout(NetworkStream s, byte[] buf)
    {
        var readTask = s.ReadAsync(buf, 0, buf.Length);
        var done = await Task.WhenAny(readTask, Task.Delay(3000));
        return done == readTask ? readTask.Result : -1;
    }

    private static int IndexOf(byte[] hay, int len, ReadOnlySpan<byte> needle)
    {
        return hay.AsSpan(0, len).IndexOf(needle);
    }

    private static async Task Write(NetworkStream s, int status, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        string reason = status switch
        {
            200 => "OK", 400 => "Bad Request", 404 => "Not Found", 413 => "Payload Too Large",
            415 => "Unsupported Media Type", 431 => "Request Header Fields Too Large", _ => "Error",
        };
        var head = $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\n" +
                   $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n";
        var h = Encoding.ASCII.GetBytes(head);
        await s.WriteAsync(h);
        await s.WriteAsync(body);
        await s.FlushAsync();
    }
}
