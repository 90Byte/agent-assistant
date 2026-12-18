// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AssistantNotify;

/// <summary>
/// Registers (or removes) the assistant-notify hooks in ~/.claude/settings.json and ~/.codex/hooks.json.
/// Only entries whose command mentions "assistant-notify" are touched; everything else is preserved,
/// and the previous file is kept as a timestamped backup. Safe to run repeatedly.
/// </summary>
public sealed class HookInstaller
{
    public const string Marker = "assistant-notify";

    private readonly string _home;
    private readonly Action<string> _log;

    public HookInstaller(string? home = null, Action<string>? log = null)
    {
        // AGENT_ASSISTANT_HOME redirects everything (used to test the installers without touching real settings).
        _home = home
                ?? NullIfEmpty(Environment.GetEnvironmentVariable("AGENT_ASSISTANT_HOME"))
                ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _log = log ?? Console.WriteLine;
    }

    public string ClaudeSettingsPath => Path.Combine(_home, ".claude", "settings.json");
    public string CodexHooksPath => Path.Combine(_home, ".codex", "hooks.json");

    /// <param name="command">The assistant-notify command to register (usually a stable path such as ~/.local/bin/assistant-notify).</param>
    /// <param name="codexStop">Also notify when a Codex turn ends.</param>
    public void Install(string command, bool codexStop = true)
    {
        string cmd = Quote(command);
        Update(ClaudeSettingsPath, createIfMissing: true, hooks =>
        {
            var c = $"{cmd} --hook claude";
            Add(hooks, "Notification", c, matcher: "permission_prompt|idle_prompt|elicitation_dialog");
            Add(hooks, "UserPromptSubmit", c);
            Add(hooks, "PostToolUse", c, matcher: "*", timeout: 3);
        });
        _log($"✓ Claude Code hooks registered: {ClaudeSettingsPath}");

        Update(CodexHooksPath, createIfMissing: true, hooks =>
        {
            var c = $"{cmd} --hook codex";
            Add(hooks, "PermissionRequest", c);
            if (codexStop) Add(hooks, "Stop", c);
            Add(hooks, "UserPromptSubmit", c);
            Add(hooks, "PostToolUse", c, timeout: 3);
        });
        _log($"✓ Codex hooks registered: {CodexHooksPath}");
    }

    public void Uninstall()
    {
        if (Update(ClaudeSettingsPath, createIfMissing: false, _ => { }))
            _log($"✓ Claude Code hooks removed: {ClaudeSettingsPath}");
        if (Update(CodexHooksPath, createIfMissing: false, _ => { }))
            _log($"✓ Codex hooks removed: {CodexHooksPath}");
    }

    /// <summary>Loads the file, strips our entries, lets <paramref name="add"/> add new ones, and saves.</summary>
    private static bool Update(string path, bool createIfMissing, Action<JsonObject> add)
    {
        if (!File.Exists(path) && !createIfMissing) return false;
        JsonObject root = new();
        if (File.Exists(path))
        {
            var text = File.ReadAllText(path).Trim();
            if (text.Length > 0)
                root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject
                       ?? throw new InvalidDataException($"{path}: the top level is not a JSON object");
        }

        if (root["hooks"] is not JsonObject hooks)
        {
            hooks = new JsonObject();
            root["hooks"] = hooks;
        }
        StripOurs(hooks);
        add(hooks);
        if (hooks.Count == 0) root.Remove("hooks");

        Save(path, root);
        return true;
    }

    /// <summary>Removes hook entries that run assistant-notify, and groups or events left empty.</summary>
    public static void StripOurs(JsonObject hooks)
    {
        foreach (var evt in hooks.Select(kv => kv.Key).ToList())
        {
            if (hooks[evt] is not JsonArray groups) continue;
            foreach (var group in groups.OfType<JsonObject>().ToList())
            {
                if (group["hooks"] is not JsonArray inner) continue;
                foreach (var h in inner.OfType<JsonObject>().Where(IsOurs).ToList()) inner.Remove(h);
                if (inner.Count == 0) groups.Remove(group);
            }
            if (groups.Count == 0) hooks.Remove(evt);
        }
    }

    private static bool IsOurs(JsonObject hook) =>
        hook["command"] is JsonValue v && v.TryGetValue<string>(out var c) && c.Contains(Marker, StringComparison.Ordinal);

    private static void Add(JsonObject hooks, string evt, string command, string? matcher = null, int timeout = 5)
    {
        var group = new JsonObject();
        if (matcher != null) group["matcher"] = matcher;
        group["hooks"] = new JsonArray(new JsonObject { ["type"] = "command", ["command"] = command, ["timeout"] = timeout });
        if (hooks[evt] is not JsonArray list)
        {
            list = new JsonArray();
            hooks[evt] = list;
        }
        list.Add((JsonNode)group); // the non-generic overload is trim-safe
    }

    private static void Save(string path, JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Copy(path, $"{path}.bak-{DateTime.Now:yyyyMMddHHmmss}", overwrite: true);
        var tmp = path + ".tmp";
        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(tmp, json + "\n");
        File.Move(tmp, path, overwrite: true);
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Quotes a path with spaces for use in a hook command line.</summary>
    public static string Quote(string path) => path.Contains(' ') && !path.StartsWith('"') ? $"\"{path}\"" : path;
}
