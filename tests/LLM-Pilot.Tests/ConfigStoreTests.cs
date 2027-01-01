using System;
using System.IO;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>Roundtrip and sanitisation of the extended configuration (UX02/UX03).</summary>
public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "llm-pilot-cfg-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void New_fields_survive_a_save_load_roundtrip()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "config.json");
        var config = new AppConfig
        {
            OllamaEndpoint = "http://127.0.0.1:11434",
            UpdateIntervalMs = 2500,
            BackgroundUpdateIntervalMs = 9000,
            DefaultKeepAliveSeconds = 900,
            ShowOwnConnections = true,
            ShowNonEstablishedConnections = true,
            PowerPricePerKwh = 0.42,
            Currency = "CHF",
            ChartWindowMinutes = 15,
            Language = "de",
            Theme = ThemeMode.Light,
            TrayDisplay = TrayDisplayMode.Vram,
            StartMinimized = true,
            MinimizeToTray = false,
        };

        ConfigStore.Save(ConfigStore.Clone(config), path);
        var loaded = ConfigStore.Load(path);

        Assert.NotNull(loaded);
        Assert.Equal(900, loaded!.DefaultKeepAliveSeconds);
        Assert.True(loaded.ShowOwnConnections);
        Assert.True(loaded.ShowNonEstablishedConnections);
        Assert.Equal(2500, loaded.UpdateIntervalMs);
        Assert.Equal(9000, loaded.BackgroundUpdateIntervalMs);
        Assert.Equal(15, loaded.ChartWindowMinutes);
        Assert.Equal(0.42, loaded.PowerPricePerKwh, 6);
        Assert.Equal("CHF", loaded.Currency);
        Assert.Equal("de", loaded.Language);
        Assert.Equal(ThemeMode.Light, loaded.Theme);
        Assert.Equal(TrayDisplayMode.Vram, loaded.TrayDisplay);
        Assert.True(loaded.StartMinimized);
        Assert.False(loaded.MinimizeToTray);
    }

    [Fact]
    public void Sanitize_clamps_out_of_range_values_and_keeps_defaults()
    {
        var sanitized = ConfigStore.Sanitize(new AppConfig
        {
            DefaultKeepAliveSeconds = -50,
            UpdateIntervalMs = 0,
            BackgroundUpdateIntervalMs = int.MaxValue,
            ChartWindowMinutes = 9999,
            PowerPricePerKwh = -3,
            Currency = "",
            OllamaEndpoint = "   ",
            Language = "xx",
        });

        Assert.True(sanitized.DefaultKeepAliveSeconds >= 0);
        Assert.True(sanitized.UpdateIntervalMs >= 100);
        Assert.Equal(10_000, sanitized.BackgroundUpdateIntervalMs); // longer ones switched the warnings off
        Assert.True(sanitized.ChartWindowMinutes >= 1);
        Assert.True(sanitized.PowerPricePerKwh >= 0);
        Assert.False(string.IsNullOrWhiteSpace(sanitized.Currency));
        Assert.False(string.IsNullOrWhiteSpace(sanitized.OllamaEndpoint));
        Assert.Equal("en", sanitized.Language);
    }

    /// <summary>The list shows after the update what it showed before, and the old member is gone.</summary>
    [Theory]
    [InlineData("All", false, true)]
    [InlineData("ExternalEstablishedOnly", true, false)]
    [InlineData("Recommended", true, true)]
    [InlineData("Recommended", false, false)]
    public void The_former_filter_preset_moves_into_the_switches(string preset, bool switches, bool expected)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "config.json");
        var value = switches ? "true" : "false";
        File.WriteAllText(path, $$"""{ "ConnectionFilter": "{{preset}}", "ShowOwnConnections": {{value}}, "ShowNonEstablishedConnections": {{value}} }""");

        var loaded = ConfigStore.Load(path)!;
        Assert.Equal((expected, expected), (loaded.ShowOwnConnections, loaded.ShowNonEstablishedConnections));
        ConfigStore.Save(loaded, path);
        Assert.DoesNotContain("ConnectionFilter", File.ReadAllText(path));
    }

    [Fact]
    public void Sanitize_defaults_filter_own_and_non_established_connections()
    {
        var sanitized = ConfigStore.Sanitize(new AppConfig());

        Assert.False(sanitized.ShowOwnConnections);
        Assert.False(sanitized.ShowNonEstablishedConnections);
        Assert.Equal(300, sanitized.DefaultKeepAliveSeconds);
    }
}
