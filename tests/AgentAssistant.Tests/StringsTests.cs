// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace AgentAssistant.Tests;

public class StringsTests
{
    [Fact]
    public void BuiltInLanguagesHaveTheSameKeys()
    {
        var en = L.Builtin("en");
        var ko = L.Builtin("ko");
        Assert.Empty(en.Keys.Except(ko.Keys));
        Assert.Empty(ko.Keys.Except(en.Keys));
    }

    [Fact]
    public void TranslationsKeepFormatPlaceholders()
    {
        var en = L.Builtin("en");
        foreach (var (key, value) in L.Builtin("ko"))
        {
            var expected = Regex.Matches(en[key], @"\{\d+\}").Select(m => m.Value).Distinct().OrderBy(x => x);
            var actual = Regex.Matches(value, @"\{\d+\}").Select(m => m.Value).Distinct().OrderBy(x => x);
            Assert.True(expected.SequenceEqual(actual), $"placeholders differ for {key}");
        }
    }

    [Fact]
    public void UnknownLanguageFallsBackToEnglish()
    {
        lock (typeof(L))
        {
            L.Apply("xx");
            Assert.Equal("en", L.Current);
            Assert.Equal("missing.key", L.T("missing.key"));
            L.Apply("en");
        }
    }
}
