// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using AssistantNotify;
using Xunit;

namespace AgentAssistant.Tests;

public sealed class HookInstallerTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "agent-assistant-hooks-" + Guid.NewGuid().ToString("N"));
    private readonly HookInstaller _installer;

    public HookInstallerTests()
    {
        Directory.CreateDirectory(_home);
        _installer = new HookInstaller(_home, _ => { });
    }

    public void Dispose() => Directory.Delete(_home, recursive: true);

    private JsonObject Read(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    private static int Count(JsonObject root, string evt) =>
        root["hooks"]?[evt] is JsonArray groups ? groups.Count : 0;

    [Fact]
    public void InstallKeepsUnrelatedSettingsAndHooks()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_installer.ClaudeSettingsPath)!);
        File.WriteAllText(_installer.ClaudeSettingsPath, """
            {
              "model": "opus",
              "hooks": {
                "PostToolUse": [ { "matcher": "Edit", "hooks": [ { "type": "command", "command": "prettier --write" } ] } ]
              }
            }
            """);

        _installer.Install("/home/me/.local/bin/assistant-notify");

        var root = Read(_installer.ClaudeSettingsPath);
        Assert.Equal("opus", (string?)root["model"]);
        Assert.Equal(2, Count(root, "PostToolUse"));
        Assert.Equal("prettier --write", (string?)root["hooks"]!["PostToolUse"]![0]!["hooks"]![0]!["command"]);
        Assert.Equal("/home/me/.local/bin/assistant-notify --hook claude", (string?)root["hooks"]!["Notification"]![0]!["hooks"]![0]!["command"]);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(_installer.ClaudeSettingsPath)!, "settings.json.bak-*"));
    }

    [Fact]
    public void InstallIsIdempotent()
    {
        _installer.Install("assistant-notify");
        _installer.Install("assistant-notify");
        var claude = Read(_installer.ClaudeSettingsPath);
        Assert.Equal(1, Count(claude, "Notification"));
        Assert.Equal(1, Count(claude, "PostToolUse"));
        var codex = Read(_installer.CodexHooksPath);
        Assert.Equal(new[] { "PermissionRequest", "Stop", "UserPromptSubmit", "PostToolUse" },
            codex["hooks"]!.AsObject().Select(kv => kv.Key));
    }

    [Fact]
    public void NoStopLeavesOutTheCodexStopHook()
    {
        _installer.Install("assistant-notify", codexStop: false);
        Assert.Equal(0, Count(Read(_installer.CodexHooksPath), "Stop"));
    }

    [Fact]
    public void UninstallRemovesOnlyOurEntries()
    {
        _installer.Install("assistant-notify");
        var root = Read(_installer.ClaudeSettingsPath);
        root["hooks"]!["Stop"] = JsonNode.Parse("""[ { "hooks": [ { "type": "command", "command": "say done" } ] } ]""");
        File.WriteAllText(_installer.ClaudeSettingsPath, root.ToJsonString());

        _installer.Uninstall();

        var after = Read(_installer.ClaudeSettingsPath);
        Assert.Equal(new[] { "Stop" }, after["hooks"]!.AsObject().Select(kv => kv.Key));
        Assert.False(Read(_installer.CodexHooksPath).ContainsKey("hooks"));
    }

    [Fact]
    public void UninstallWithoutFilesCreatesNothing()
    {
        _installer.Uninstall();
        Assert.False(File.Exists(_installer.ClaudeSettingsPath));
        Assert.False(File.Exists(_installer.CodexHooksPath));
    }

    [Fact]
    public void PathsWithSpacesAreQuoted()
    {
        _installer.Install("/Users/me/My Tools/assistant-notify");
        var cmd = (string?)Read(_installer.CodexHooksPath)["hooks"]!["Stop"]![0]!["hooks"]![0]!["command"];
        Assert.Equal("\"/Users/me/My Tools/assistant-notify\" --hook codex", cmd);
    }
}
