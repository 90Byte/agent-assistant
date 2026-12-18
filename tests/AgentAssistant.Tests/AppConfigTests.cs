// SPDX-License-Identifier: GPL-3.0-or-later
using Xunit;

namespace AgentAssistant.Tests;

public class AppConfigTests
{
    [Fact]
    public void ScaleDefaultsDependOnCharacterType()
    {
        var c = new AppConfig();
        Assert.Equal(1.0, c.ScaleFor("clipper", isAcs: false));
        Assert.Equal(1.5, c.ScaleFor("CLIPPIT", isAcs: true));
    }

    [Fact]
    public void PerCharacterScaleWinsAndIsClamped()
    {
        var c = new AppConfig();
        c.CharacterScales["clippit"] = 2.0;
        Assert.Equal(2.0, c.ScaleFor("CLIPPIT", isAcs: true)); // case-insensitive
        c.CharacterScales["huge"] = 99;
        Assert.Equal(AppConfig.MaxScale, c.ScaleFor("huge", isAcs: true));
    }

    [Fact]
    public void ScalesStayCaseInsensitiveAfterLoading()
    {
        var c = System.Text.Json.JsonSerializer.Deserialize<AppConfig>("""{"CharacterScales":{"CLIPPIT":2.5}}""")!;
        Assert.Equal(2.5, c.ScaleFor("clippit", isAcs: true));
    }
}
