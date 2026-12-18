// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.Json.Nodes;
using AssistantNotify;
using Xunit;

namespace AgentAssistant.Tests;

public class HookMapperTests
{
    private static HookAction? Map(string source, string json) => HookMapper.Map(source, JsonNode.Parse(json)!.AsObject());

    [Fact]
    public void CodexPermissionRequestDescribesTheTool()
    {
        var a = Map("codex", """{"hook_event_name":"PermissionRequest","session_id":"s1","cwd":"/work/agent-assistant","tool_name":"Bash","tool_input":{"command":"npm publish"}}""");
        Assert.NotNull(a);
        Assert.Equal(HookActionKind.Notify, a.Kind);
        Assert.Equal("""{"source":"codex","kind":"permission","session":"s1","project":"agent-assistant","message":"Bash: npm publish"}""",
            a.Payload!.ToJsonString());
    }

    [Fact]
    public void NoTitleIsSentSoTheAppCanLocalizeIt()
    {
        var a = Map("claude", """{"hook_event_name":"Notification","notification_type":"permission_prompt","message":"Claude needs your permission"}""");
        Assert.False(a!.Payload!.ContainsKey("title"));
        Assert.Equal("permission", (string?)a.Payload["kind"]);
    }

    [Theory]
    [InlineData("permission_prompt", "permission")]
    [InlineData("idle_prompt", "idle")]
    [InlineData("elicitation_dialog", "question")]
    [InlineData("something_new", "info")]
    public void ClaudeNotificationTypes(string type, string kind)
    {
        var a = Map("claude", $$"""{"hook_event_name":"Notification","notification_type":"{{type}}"}""");
        Assert.Equal(kind, (string?)a!.Payload!["kind"]);
    }

    [Fact]
    public void AuthSuccessIsIgnored() =>
        Assert.Null(Map("claude", """{"hook_event_name":"Notification","notification_type":"auth_success"}"""));

    [Theory]
    [InlineData("UserPromptSubmit")]
    [InlineData("PostToolUse")]
    [InlineData("SessionEnd")]
    public void UserActivityClearsTheSession(string evt)
    {
        var a = Map("codex", $$"""{"hook_event_name":"{{evt}}","session_id":"abc"}""");
        Assert.Equal(new HookAction(HookActionKind.Clear, Session: "abc"), a);
        Assert.Null(Map("codex", $$"""{"hook_event_name":"{{evt}}"}"""));
    }

    [Fact]
    public void StopNotifiesUnlessAlreadyInAStopHook()
    {
        var a = Map("codex", """{"hook_event_name":"Stop","session_id":"s","last_assistant_message":"All done."}""");
        Assert.Equal("done", (string?)a!.Payload!["kind"]);
        Assert.Equal("All done.", (string?)a.Payload["message"]);
        Assert.Null(Map("codex", """{"hook_event_name":"Stop","stop_hook_active":true}"""));
    }

    [Fact]
    public void LongMessagesAreShortened()
    {
        var text = new string('x', 1000);
        Assert.Equal(300, HookMapper.Shorten(text, 300).Length);
        Assert.EndsWith("…", HookMapper.Shorten(text, 300));
        Assert.Equal("short", HookMapper.Shorten("  short  "));
    }

    [Theory]
    [InlineData("/home/me/proj/", "proj")]
    [InlineData(@"C:\work\repo", "repo")]
    [InlineData("", "")]
    public void ProjectNameFromCwd(string cwd, string expected) => Assert.Equal(expected, HookMapper.ProjectName(cwd));

    [Fact]
    public void ToolDescriptionFallsBack()
    {
        Assert.Equal("Edit: /a/b.cs", HookMapper.DescribeTool("Edit", JsonNode.Parse("""{"file_path":"/a/b.cs"}""")));
        Assert.Equal("Bash: ls -la", HookMapper.DescribeTool("Bash", JsonNode.Parse("""{"command":["ls","-la"]}""")));
        Assert.Equal("Fetch", HookMapper.DescribeTool("Fetch", null));
        Assert.Equal("tool", HookMapper.DescribeTool("", null));
    }
}
