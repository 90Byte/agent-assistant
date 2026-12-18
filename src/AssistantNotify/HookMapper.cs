// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace AssistantNotify;

public enum HookActionKind { Notify, Clear }

/// <summary>What a hook event should do: show a notification, or clear a session's notification.</summary>
public sealed record HookAction(HookActionKind Kind, JsonObject? Payload = null, string? Session = null);

/// <summary>
/// Maps Claude Code / Codex hook events to Agent Assistant requests.
/// Titles and default messages are left out on purpose: the app fills them in the user's UI language.
/// </summary>
public static class HookMapper
{
    public static HookAction? Map(string source, JsonObject ev)
    {
        string name = Str(ev, "hook_event_name");
        string? session = NullIfEmpty(Str(ev, "session_id"));
        string project = ProjectName(Str(ev, "cwd"));

        switch (name)
        {
            // The user came back and did something: clear that session's notification.
            case "UserPromptSubmit" or "PostToolUse" or "SessionEnd" or "Interrupt":
                return session != null ? new HookAction(HookActionKind.Clear, Session: session) : null;

            case "Notification": // Claude Code
            {
                string type = Str(ev, "notification_type");
                if (type == "auth_success") return null;
                string kind = type switch
                {
                    "permission_prompt" => "permission",
                    "idle_prompt" => "idle",
                    "elicitation_dialog" => "question",
                    _ => "info",
                };
                return Notify(source, kind, session, project, Shorten(Str(ev, "message")));
            }

            case "PermissionRequest": // Codex
                return Notify(source, "permission", session, project, DescribeTool(Str(ev, "tool_name"), ev["tool_input"]));

            case "Stop":
                if (ev["stop_hook_active"] is JsonValue v && v.TryGetValue<bool>(out var active) && active) return null;
                return Notify(source, "done", session, project, Shorten(Str(ev, "last_assistant_message"), 300));

            default:
                return null;
        }
    }

    private static HookAction Notify(string source, string kind, string? session, string project, string message)
    {
        var payload = new JsonObject { ["source"] = source, ["kind"] = kind };
        if (session != null) payload["session"] = session;
        if (project.Length > 0) payload["project"] = project;
        if (message.Length > 0) payload["message"] = message;
        return new HookAction(HookActionKind.Notify, payload);
    }

    /// <summary>A one-line description of the tool call waiting for approval.</summary>
    public static string DescribeTool(string toolName, JsonNode? toolInput)
    {
        if (toolInput is JsonObject input)
        {
            foreach (var key in new[] { "description", "command", "cmd", "file_path", "path", "url", "pattern" })
            {
                string text = input[key] switch
                {
                    JsonArray arr => string.Join(" ", arr.Select(x => x?.ToString() ?? "")),
                    JsonValue val when val.TryGetValue<string>(out var s) => s,
                    JsonNode other => other.ToJsonString(),
                    null => "",
                };
                if (text.Trim().Length > 0) return $"{toolName}: {Shorten(text, 300)}";
            }
        }
        return toolName.Length > 0 ? toolName : "tool";
    }

    /// <summary>Last component of a path, accepting both / and \ separators.</summary>
    public static string ProjectName(string cwd)
    {
        var trimmed = cwd.TrimEnd('/', '\\');
        if (trimmed.Length == 0) return cwd;
        int i = trimmed.LastIndexOfAny(new[] { '/', '\\' });
        return i >= 0 ? trimmed[(i + 1)..] : trimmed;
    }

    public static string Shorten(string text, int max = 400)
    {
        text = text.Trim();
        return text.Length <= max ? text : text[..(max - 1)] + "…";
    }

    private static string Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;
}
