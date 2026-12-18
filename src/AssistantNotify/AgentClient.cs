// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace AssistantNotify;

/// <summary>Talks to the Agent Assistant app over its local HTTP API, starting the app if needed.</summary>
public sealed class AgentClient : IDisposable
{
    public string BaseUrl { get; }
    private readonly string _host;
    private readonly int _port;
    private const int TimeoutMs = 1500;

    public AgentClient(string? baseUrl = null)
    {
        BaseUrl = (baseUrl ?? Environment.GetEnvironmentVariable("AGENT_ASSISTANT_URL") ?? "http://127.0.0.1:47823").TrimEnd('/');
        var uri = new Uri(BaseUrl);
        _host = uri.Host;
        _port = uri.Port;
    }

    public JsonNode? Health()
    {
        try { return JsonNode.Parse(Send("GET", "/health", null)); }
        catch { return null; }
    }

    public JsonNode? Post(string path, JsonObject payload)
    {
        var body = Send("POST", path, payload.ToJsonString());
        return body.Length > 0 ? JsonNode.Parse(body) : new JsonObject();
    }

    /// <summary>
    /// A minimal HTTP/1.1 request over a plain socket. The app is local, so there is no proxy,
    /// TLS or redirect to handle, and this starts far faster than HttpClient (hooks run on every tool call).
    /// </summary>
    private string Send(string method, string path, string? json)
    {
        using var tcp = new TcpClient { NoDelay = true, SendTimeout = TimeoutMs, ReceiveTimeout = TimeoutMs };
        if (!tcp.ConnectAsync(_host, _port).Wait(TimeoutMs)) throw new HttpRequestException("connection timed out");
        using var stream = tcp.GetStream();

        var content = json != null ? Encoding.UTF8.GetBytes(json) : Array.Empty<byte>();
        var head = new StringBuilder()
            .Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n")
            .Append("Host: ").Append(_host).Append(':').Append(_port).Append("\r\n")
            .Append("Connection: close\r\n");
        if (json != null)
            head.Append("Content-Type: application/json; charset=utf-8\r\nContent-Length: ").Append(content.Length).Append("\r\n");
        head.Append("\r\n");
        stream.Write(Encoding.ASCII.GetBytes(head.ToString()));
        stream.Write(content);

        using var response = new MemoryStream();
        stream.CopyTo(response);
        var text = Encoding.UTF8.GetString(response.GetBuffer(), 0, (int)response.Length);
        int split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (!text.StartsWith("HTTP/1.", StringComparison.Ordinal) || split < 0) throw new HttpRequestException("invalid response");
        return text[(split + 4)..];
    }

    public JsonNode? Notify(JsonObject payload, bool autostart = true)
    {
        try { return Post("/notify", payload); }
        catch (Exception e) when (IsUnreachable(e) && autostart && StartApp())
        {
            return Post("/notify", payload);
        }
    }

    /// <summary>True for errors meaning "the app is not listening".</summary>
    public static bool IsUnreachable(Exception e) =>
        e is HttpRequestException or SocketException or IOException
        || (e is AggregateException a && a.InnerException is SocketException);

    public JsonNode? Clear(string? session)
    {
        var payload = new JsonObject();
        if (!string.IsNullOrEmpty(session)) payload["session"] = session;
        return Post("/clear", payload);
    }

    /// <summary>Starts the app if it can be found, then waits up to 6 seconds for it to answer.</summary>
    public bool StartApp()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AGENT_ASSISTANT_NO_AUTOSTART"))) return false;
        var app = AppLocator.Find();
        if (app == null) return false;
        try
        {
            var psi = app.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("open", new[] { "-g", "-a", app })
                : OperatingSystem.IsLinux() && File.Exists("/usr/bin/setsid")
                    // WSL: detach from the hook's session so the app outlives the terminal.
                    ? new ProcessStartInfo("/usr/bin/setsid", new[] { app })
                    : new ProcessStartInfo(app);
            // Never let the app inherit our stdio: the agent waits for those pipes to close.
            psi.UseShellExecute = false;
            psi.RedirectStandardInput = psi.RedirectStandardOutput = psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            using var p = Process.Start(psi);
            p?.StandardInput.Close();
        }
        catch { return false; }

        for (int i = 0; i < 24; i++)
        {
            Thread.Sleep(250);
            if (Health() != null) return true;
        }
        return false;
    }

    public void Dispose() { }
}

/// <summary>Finds the Agent Assistant app to start: an .app bundle on macOS, AgentAssistant.exe elsewhere (also from WSL).</summary>
public static class AppLocator
{
    public const string AppPathFile = "agent-assistant-app-path";

    public static string? Find()
    {
        var env = Environment.GetEnvironmentVariable("AGENT_ASSISTANT_EXE");
        if (!string.IsNullOrEmpty(env)) return env;

        string dir = SelfDirectory();
        // install.sh may copy the CLI out of the repository (WSL: Linux disks are much faster than /mnt/c)
        // and records where the app is in a file next to it.
        var recorded = Path.Combine(dir, AppPathFile);
        if (File.Exists(recorded))
        {
            var p = File.ReadAllText(recorded).Trim();
            if (p.Length > 0 && (File.Exists(p) || Directory.Exists(p))) return p;
        }
        if (OperatingSystem.IsMacOS())
        {
            // When installed inside the bundle (…/AgentAssistant.app/Contents/MacOS/assistant-notify)
            for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
                if (d.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return d.FullName;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var c in new[] { Path.Combine(home, "Applications", "AgentAssistant.app"), "/Applications/AgentAssistant.app" })
                if (Directory.Exists(c)) return c;
            return null;
        }

        // Windows: next to us. WSL: dist/linux-x64/assistant-notify -> dist/win/AgentAssistant.exe
        foreach (var c in new[]
                 {
                     Path.Combine(dir, "AgentAssistant.exe"),
                     Path.Combine(dir, "..", "win", "AgentAssistant.exe"),
                     Path.Combine(dir, "..", "win-x64", "AgentAssistant.exe"),
                 })
            if (File.Exists(c)) return Path.GetFullPath(c);
        return null;
    }

    /// <summary>Directory of this executable, with symlinks (such as ~/.local/bin/assistant-notify) resolved.</summary>
    public static string SelfDirectory()
    {
        var path = Environment.ProcessPath ?? AppContext.BaseDirectory;
        try
        {
            var target = File.ResolveLinkTarget(path, returnFinalTarget: true);
            if (target != null) path = target.FullName;
        }
        catch { }
        return Path.GetDirectoryName(path) ?? AppContext.BaseDirectory;
    }
}
