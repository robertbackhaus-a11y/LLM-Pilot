using LLM_Pilot.Core.Formatting;
using Xunit;

namespace LLM_Pilot.Tests;

public class KeepAliveTextTests
{
    [Theory]
    [InlineData("1.5h", 5400)]
    [InlineData("1,5h", 5400)]
    [InlineData(" 5 M ", 300)]
    [InlineData("30s", 30)]
    [InlineData("90", 90)]
    [InlineData("0", 0)]
    [InlineData("0.5s", 1)]
    [InlineData("168h", 604800)]
    public void Times_are_read_with_either_separator(string text, int expected)
    {
        Assert.True(KeepAliveText.TryParse(text, out var seconds));
        Assert.Equal(expected, seconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("h")]
    [InlineData("5x")]
    [InlineData("1h30m")]
    [InlineData("-1")]
    [InlineData("169h")]
    public void Anything_else_is_an_error(string text) => Assert.False(KeepAliveText.TryParse(text, out _));
}
