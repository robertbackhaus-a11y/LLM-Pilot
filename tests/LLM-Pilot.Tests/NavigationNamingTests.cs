using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// ST01/N1 regression guard: the navigation area named "Backends" in the UI must also be named
/// "Backends" in the code (button name, click handler, view enum member). Before this fix the
/// identifiers were `OllamaButton`/`OllamaView_Click`/`DashboardView.Ollama` while the visible label
/// read "Backends", which made the area hard to find and let the header ordering comment rot.
/// The XAML and the code-behind are parsed as text; no WPF runtime is needed.
/// </summary>
public class NavigationNamingTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LLM-Pilot.sln")))
            dir = dir.Parent;
        if (dir is null) throw new InvalidOperationException("Repository root (LLM-Pilot.sln) not found from " + AppContext.BaseDirectory);
        return dir.FullName;
    }

    private static string Source(string relativePath)
    {
        var path = Path.Combine(new[] { FindRepoRoot() }.Concat(relativePath.Split(Path.DirectorySeparatorChar)).ToArray());
        Assert.True(File.Exists(path), relativePath + " must exist at " + path);
        return File.ReadAllText(path);
    }

    private static string Xaml() => Source(Path.Combine("src", "LLM-Pilot", "MainWindow.xaml"));
    private static string CodeBehind() => string.Join("\n", new[] { "MainWindow.xaml.cs", "MainWindow.Metrics.cs", "MainWindow.Models.cs", "MainWindow.Providers.cs", "MainWindow.Updates.cs", "MainWindow.Usage.cs" }.Select(f => Source(Path.Combine("src", "LLM-Pilot", f))));

    [Fact]
    public void The_backends_navigation_entry_uses_backends_identifiers_in_the_xaml()
    {
        var text = Xaml();
        Assert.DoesNotContain("OllamaButton", text);
        Assert.DoesNotContain("OllamaView_Click", text);
        var button = Regex.Matches(text, @"<Button\s+x:Name=""BackendsButton""[^>]*Click=""BackendsView_Click""")
            .Count;
        Assert.Equal(1, button);
        Assert.Contains(@"x:Name=""BackendsButton"" Content=""Backends"" Click=""BackendsView_Click""", text);
    }

    [Fact]
    public void The_view_enum_and_handler_are_named_backends()
    {
        var text = CodeBehind();
        Assert.DoesNotContain("DashboardView.Ollama", text);
        Assert.DoesNotContain("OllamaView_Click", text);
        Assert.Contains("private enum DashboardView { Overview, Energy, Analytics, Diagnostics, Backends }", text);
        Assert.Contains("private void BackendsView_Click(object sender, RoutedEventArgs e)", text);
        Assert.Contains("=> SetView(DashboardView.Backends);", text);
        Assert.Contains("MarkActiveTab(BackendsButton, view == DashboardView.Backends);", text);
    }

    [Fact]
    public void Every_navigation_button_in_the_xaml_has_a_matching_handler_in_the_code_behind()
    {
        var xaml = Xaml();
        var code = CodeBehind();
        var handlers = Regex.Matches(xaml, @"Click=""([A-Za-z_][A-Za-z0-9_]*)""")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(handlers);
        foreach (var handler in handlers)
        {
            Assert.Contains(handler, code);
        }
    }

    [Fact]
    public void The_header_order_comment_matches_the_actual_button_order()
    {
        var text = Xaml();
        var order = Regex.Matches(text, @"x:Name=""(OverviewButton|EnergyButton|DiagnosticsButton|AnalyticsButton|BackendsButton|SettingsButton)""")
            .Select(m => m.Groups[1].Value)
            .ToList();
        Assert.Equal(new[] { "OverviewButton", "EnergyButton", "DiagnosticsButton", "AnalyticsButton", "BackendsButton", "SettingsButton" }, order);
        // The stale comment claimed "Übersicht -> Energie & Kosten -> Analytics -> Ollama".
        Assert.DoesNotContain("Analytics -> Ollama", text);
        Assert.Contains("Overview -> Energy & Costs -> Diagnostics -> Analytics -> Backends -> Settings", text);
    }
}
