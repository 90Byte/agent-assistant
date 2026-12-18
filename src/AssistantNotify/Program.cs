// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AssistantNotify;

public static class Program
{
    private const string Usage = """
        assistant-notify: send notifications to Agent Assistant, the desktop overlay for coding agents.

        Usage
          assistant-notify [options] "message"
              -t, --title TEXT      short title
              -k, --kind KIND       request | permission | question | idle | done | error | info (default: request)
              -s, --source NAME     agent name: claude, codex, ... (default: $AGENT_ASSISTANT_SOURCE)
                  --session ID      one notification per session; a newer one replaces it
                  --project NAME    project label (default: current folder name)
                  --no-autostart    do not start the app if it is not running
          assistant-notify --hook claude|codex     hook mode: reads the event JSON from stdin
          assistant-notify --clear [--session ID]  clear notifications (all, unless --session is given)
          assistant-notify --ping                  check whether the app is running
          assistant-notify --install-hooks [--command PATH] [--no-stop]
                                                register hooks for Claude Code and Codex
          assistant-notify --uninstall-hooks       remove them again

        Hook mode never writes to stdout and always exits 0, so it never interferes with the agent.
        Environment: AGENT_ASSISTANT_URL (default http://127.0.0.1:47823), AGENT_ASSISTANT_EXE (app to start),
                     AGENT_ASSISTANT_NO_AUTOSTART=1
        """;

    private static readonly JsonSerializerOptions Pretty = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Options o;
        try { o = Options.Parse(args); }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine($"assistant-notify: {e.Message}\n\n{Usage}");
            return 2;
        }

        if (o.Help)
        {
            Console.WriteLine(Usage);
            return 0;
        }
        if (o.Hook != null) return RunHook(o.Hook);

        try
        {
            if (o.InstallHooks)
            {
                new HookInstaller().Install(o.Command ?? Environment.ProcessPath ?? "assistant-notify", codexStop: !o.NoStop);
                return 0;
            }
            if (o.UninstallHooks)
            {
                new HookInstaller().Uninstall();
                return 0;
            }

            using var client = new AgentClient();
            if (o.Ping)
            {
                var health = client.Health();
                Console.WriteLine(health != null ? health.ToJsonString(Pretty) : "Agent Assistant is not running.");
                return health != null ? 0 : 1;
            }
            if (o.Clear)
            {
                Console.WriteLine(client.Clear(o.Session)?.ToJsonString(Pretty));
                return 0;
            }

            string message = string.Join(" ", o.Message).Trim();
            if (message.Length == 0 && Console.IsInputRedirected) message = Console.In.ReadToEnd().Trim();
            if (message.Length == 0)
            {
                Console.Error.WriteLine($"assistant-notify: a message is required\n\n{Usage}");
                return 2;
            }

            var payload = new JsonObject { ["message"] = message, ["kind"] = o.Kind };
            if (o.Title.Length > 0) payload["title"] = o.Title;
            if (o.Source.Length > 0) payload["source"] = o.Source;
            if (o.Session != null) payload["session"] = o.Session;
            payload["project"] = o.Project ?? HookMapper.ProjectName(Directory.GetCurrentDirectory());
            Console.WriteLine(client.Notify(payload, autostart: !o.NoAutostart)?.ToJsonString(Pretty));
            return 0;
        }
        catch (Exception e) when (AgentClient.IsUnreachable(e))
        {
            Console.Error.WriteLine($"assistant-notify: cannot reach Agent Assistant at {new AgentClient().BaseUrl}: {(e.InnerException ?? e).Message}");
            return 2;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"assistant-notify: {e.Message}");
            return 2;
        }
    }

    /// <summary>Hook mode: never fails, never prints, never blocks the agent for long.</summary>
    private static int RunHook(string source)
    {
        try
        {
            var raw = Console.In.ReadToEnd();
            if (raw.Trim().Length == 0 || JsonNode.Parse(raw) is not JsonObject ev) return 0;
            var action = HookMapper.Map(source, ev);
            if (action == null) return 0;
            using var client = new AgentClient();
            if (action.Kind == HookActionKind.Clear)
                client.Clear(action.Session); // only when the app is running: no autostart for clearing
            else
                client.Notify(action.Payload!);
        }
        catch
        {
            // A hook must never fail.
        }
        return 0;
    }
}


/// <summary>Command-line options. Unknown flags are errors; everything else is the message.</summary>
public sealed class Options
{
    public List<string> Message { get; } = new();
    public string Title { get; private set; } = "";
    public string Kind { get; private set; } = "request";
    public string Source { get; private set; } = Environment.GetEnvironmentVariable("AGENT_ASSISTANT_SOURCE") ?? "";
    public string? Session { get; private set; }
    public string? Project { get; private set; }
    public string? Hook { get; private set; }
    public string? Command { get; private set; }
    public bool Clear { get; private set; }
    public bool Ping { get; private set; }
    public bool NoAutostart { get; private set; }
    public bool InstallHooks { get; private set; }
    public bool UninstallHooks { get; private set; }
    public bool NoStop { get; private set; }
    public bool Help { get; private set; }

    public static Options Parse(IReadOnlyList<string> args)
    {
        var o = new Options();
        bool rest = false;
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            if (rest || a == "-" || !a.StartsWith('-'))
            {
                o.Message.Add(a);
                continue;
            }
            string Value()
            {
                if (i + 1 >= args.Count) throw new ArgumentException($"{a} needs a value");
                return args[++i];
            }
            switch (a)
            {
                case "--": rest = true; break;
                case "-t" or "--title": o.Title = Value(); break;
                case "-k" or "--kind": o.Kind = Value(); break;
                case "-s" or "--source": o.Source = Value(); break;
                case "--session": o.Session = Value(); break;
                case "--project": o.Project = Value(); break;
                case "--command": o.Command = Value(); break;
                case "--hook":
                    o.Hook = Value();
                    if (o.Hook is not ("claude" or "codex")) throw new ArgumentException("--hook must be claude or codex");
                    break;
                case "--clear": o.Clear = true; break;
                case "--ping": o.Ping = true; break;
                case "--no-autostart": o.NoAutostart = true; break;
                case "--install-hooks": o.InstallHooks = true; break;
                case "--uninstall-hooks": o.UninstallHooks = true; break;
                case "--no-stop": o.NoStop = true; break;
                case "-h" or "--help": o.Help = true; break;
                default: throw new ArgumentException($"unknown option {a}");
            }
        }
        return o;
    }
}
