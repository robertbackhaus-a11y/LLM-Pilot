using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using LLM_Pilot;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>Regression guards for the settings window and the light theme; the XAML is read as text.</summary>
public class SettingsWindowTests
{
    private static string Source(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LLM-Pilot.sln"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "src", "LLM-Pilot", file));
    }

    [Theory]
    [InlineData("SettingsWindow.xaml")]
    [InlineData("MainWindow.xaml")]
    public void Every_text_of_a_window_has_a_translation(string file)
    {
        var sameInEveryLanguage = new[] { "LLM-PILOT", "GPU", "CPU", "RAM", "n/a" };
        var texts = Regex.Matches(Source(file), @"\b(?:Text|Content|Header|ToolTip|Title|Label)=""([^""{]+)""")
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).Distinct().ToList();
        Assert.True(texts.Count > 30);
        texts.RemoveAll(t => t.All(c => c is >= '\uE000' and <= '\uF8FF')); // icon glyphs, not texts
        Assert.DoesNotContain(texts.Except(sameInEveryLanguage), t => !Strings.IsKnown(t));
    }

    /// <summary>A StaticResource style keeps the dark brushes after the change to the light theme.</summary>
    [Theory]
    [InlineData("MainWindow.xaml")]
    [InlineData("SettingsWindow.xaml")]
    public void Theme_styles_are_referenced_dynamically(string file)
        => Assert.DoesNotMatch(@"\{StaticResource (CardStyle|SectionTitleStyle|DataGridStyle|PrimaryButtonStyle)\}", Source(file));

    [Fact]
    public void Dark_and_light_theme_differ_only_in_their_colours()
    {
        static string Neutral(string xaml) => Regex.Replace(Regex.Replace(xaml, "<!--.*?-->", "", RegexOptions.Singleline), "#[0-9A-F]{8}", "#");
        Assert.Equal(Neutral(Source(Path.Combine("Themes", "Dark.xaml"))), Neutral(Source(Path.Combine("Themes", "Light.xaml"))));
    }

    [Fact]
    public void A_translated_text_can_be_switched_back()
    {
        var previous = Strings.Current;
        var element = new object();
        try
        {
            Strings.Set(UiLanguage.German);
            Assert.Equal("Währung", Strings.Retranslate(element, "Text", "Currency"));
            Strings.Set(UiLanguage.English);
            Assert.Equal("Currency", Strings.Retranslate(element, "Text", "Währung"));
            Assert.Null(Strings.Retranslate(element, "Text", "qwen3-coder:30b"));
        }
        finally { Strings.Set(previous); }
    }
}
