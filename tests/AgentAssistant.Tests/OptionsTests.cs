// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using AssistantNotify;
using Xunit;

namespace AgentAssistant.Tests;

public class OptionsTests
{
    [Fact]
    public void ParsesNotificationArguments()
    {
        var o = Options.Parse(new[] { "--source", "claude", "-k", "question", "-t", "Pick one", "staging", "or", "prod?" });
        Assert.Equal("claude", o.Source);
        Assert.Equal("question", o.Kind);
        Assert.Equal("Pick one", o.Title);
        Assert.Equal("staging or prod?", string.Join(" ", o.Message));
    }

    [Fact]
    public void DoubleDashEndsOptions() =>
        Assert.Equal(new[] { "--not-an-option" }, Options.Parse(new[] { "--", "--not-an-option" }).Message);

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--title")]
    [InlineData("--hook", "gemini")]
    public void RejectsBadArguments(params string[] args) =>
        Assert.Throws<ArgumentException>(() => Options.Parse(args));
}
