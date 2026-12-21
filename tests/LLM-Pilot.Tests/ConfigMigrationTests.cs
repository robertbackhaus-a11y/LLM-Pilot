using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// v1.0.0 compatibility contract for %APPDATA%\LLM-Pilot\config.json:
/// a config from v0.9.x (including v0.8.0 heritage) loads without an exception and without losing data,
/// unknown fields are preserved when this version saves again, and a downgrade to v0.9.2 still finds every
/// member it knows.
/// </summary>
public sealed class ConfigMigrationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "llm-pilot-mig-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    private string Write(string json)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>A v0.9.x file: has diagnostics fields, an unknown future member and an unknown enum value.</summary>
    private const string V09xJson = """
    {
      "OllamaEndpoint": "http://127.0.0.1:11434",
      "BackendKind": "ollama",
      "Backends": [ { "Id": "127.0.0.1:11434", "Name": "main", "Kind": "ollama",
                      "Endpoint": "http://127.0.0.1:11434", "Active": true } ],
      "UpdateIntervalMs": 2000,
      "PowerPricePerKwh": 0.42,
      "Currency": "EUR",
      "Language": "de",
      "Theme": "dark",
      "DefaultKeepAliveSeconds": 600,
      "ChartWindowMinutes": 10,
      "EnergyHistoryRetentionDays": 90,
      "OverviewSlots_": { "gpu": "1", "vram": null },
      "DiagnosticGpuUtilizationHighPercent": 88,
      "DiagnosticRuntimeWindowMinutes": 20,
      "DiagnosticHistoryRetentionDays": 45,
      "TrayDisplay": "GpuUtilization",
      "ConnectionFilter": "Recommended",
      "BrandNewSettingFromANewerVersion": { "nested": [1, 2, 3] },
      "AnotherUnknownFlag": true
    }
    """;

    /// <summary>A v0.8.0-heritage file: single endpoint only, no Backends list, no diagnostics fields.</summary>
    private const string V080Json = """
    {
      "OllamaEndpoint": "http://192.168.1.20:11434",
      "BackendKind": "ollama",
      "UpdateIntervalMs": 3000,
      "BackgroundUpdateIntervalMs": 8000,
      "DefaultKeepAliveSeconds": 120,
      "PowerPricePerKwh": 0.31,
      "Currency": "CHF",
      "Language": "de",
      "Theme": "Light",
      "TrayDisplay": "Vram",
      "MinimizeToTray": false,
      "StartMinimized": true,
      "ChartWindowMinutes": 30,
      "EnergyHistoryEnabled": true,
      "EnergyHistoryRetentionDays": 60,
      "OverviewSlots_": { "gpu": "2" }
    }
    """;

    [Fact]
    public void V09xConfig_Loads_WithoutLoss_And_UnknownMembers_Survive_A_ReSave()
    {
        var path = Write(V09xJson);
        var loaded = ConfigStore.Load(path)!;

        // Known values are kept, not overwritten by defaults.
        Assert.Equal(2000, loaded.UpdateIntervalMs);
        Assert.Equal(0.42, loaded.PowerPricePerKwh, 6);
        Assert.Equal("de", loaded.Language);
        Assert.Equal(600, loaded.DefaultKeepAliveSeconds);
        Assert.Equal(88, loaded.DiagnosticGpuUtilizationHighPercent, 6);
        Assert.Equal(45, loaded.DiagnosticHistoryRetentionDays);
        Assert.Single(loaded.Backends);
        Assert.Contains("gpu", loaded.OverviewSlots_.Keys);

        // Save again: unknown members from the newer version are written back unchanged.
        var outPath = Path.Combine(_dir, "saved.json");
        ConfigStore.Save(loaded, outPath);
        using var doc = JsonDocument.Parse(File.ReadAllText(outPath));
        Assert.True(doc.RootElement.TryGetProperty("BrandNewSettingFromANewerVersion", out var kept));
        Assert.Equal(3, kept.GetProperty("nested").GetArrayLength());
        Assert.True(doc.RootElement.TryGetProperty("AnotherUnknownFlag", out var flag));
        Assert.Equal(JsonValueKind.True, flag.ValueKind);

        // And the saved file loads again with the same content (idempotence).
        var reloaded = ConfigStore.Load(outPath)!;
        Assert.Equal(loaded.UpdateIntervalMs, reloaded.UpdateIntervalMs);
        Assert.NotNull(reloaded.ExtensionData);
        Assert.True(reloaded.ExtensionData!.ContainsKey("BrandNewSettingFromANewerVersion"));
    }

    [Fact]
    public void V080HeritageConfig_Loads_And_Migrates_To_Backend_List_Without_Losing_Settings()
    {
        var loaded = ConfigStore.Load(Write(V080Json))!;

        // v0.8.0 has no Backends member: the legacy endpoint becomes the single active backend.
        Assert.Single(loaded.Backends);
        Assert.Equal("http://192.168.1.20:11434", loaded.Backends[0].Endpoint);
        Assert.True(loaded.Backends[0].Active);
        Assert.Equal("http://192.168.1.20:11434", loaded.OllamaEndpoint);

        // Every setting that existed in v0.8.0 survived.
        Assert.Equal(3000, loaded.UpdateIntervalMs);
        Assert.Equal(8000, loaded.BackgroundUpdateIntervalMs);
        Assert.Equal(120, loaded.DefaultKeepAliveSeconds);
        Assert.Equal(0.31, loaded.PowerPricePerKwh, 6);
        Assert.Equal("CHF", loaded.Currency);
        Assert.Equal("de", loaded.Language);
        Assert.Equal(ThemeMode.Light, loaded.Theme);
        Assert.Equal(TrayDisplayMode.Vram, loaded.TrayDisplay);
        Assert.False(loaded.MinimizeToTray);
        Assert.True(loaded.StartMinimized);
        Assert.Equal(60, loaded.EnergyHistoryRetentionDays);
        Assert.Contains("gpu", loaded.OverviewSlots_.Keys);

        // Diagnostics fields added later simply take their defaults - nothing of the old file is overwritten.
        Assert.Equal(90, loaded.DiagnosticGpuUtilizationHighPercent);
    }

    [Fact]
    public void Unknown_Enum_Value_Falls_Back_To_Default_Instead_Of_Failing_The_Load()
    {
        var json = V09xJson.Replace("\"TrayDisplay\": \"GpuUtilization\"", "\"TrayDisplay\": \"SomeFutureMode\"")
                            .Replace("\"ConnectionFilter\": \"Recommended\"", "\"ConnectionFilter\": 7");
        var loaded = ConfigStore.Load(Write(json));

        Assert.NotNull(loaded);
        Assert.Equal(TrayDisplayMode.GpuUtilization, loaded!.TrayDisplay);          // default, not an exception
        Assert.Equal(ConnectionFilterPreset.All, loaded.ConnectionFilter);          // numeric 7 maps to All (0)
        Assert.Equal(2000, loaded.UpdateIntervalMs);                                 // rest of the file still loads
    }

    [Fact]
    public void Malformed_File_Yields_Defaults_And_Keeps_A_Defekt_Copy()
    {
        var path = Write("{ this is not json");
        var loaded = ConfigStore.Load(path);

        Assert.Null(loaded);                                        // caller starts with defaults, no exception
        Assert.True(File.Exists(path + ".defekt"));                   // user data is never silently overwritten
    }

    [Fact]
    public void Downgrade_Scenario_Old_Version_Still_Finds_Every_Member_It_Knows()
    {
        // A v1.0.0 file (with extension data) is read by v0.9.2: System.Text.Json ignores unknown members,
        // so simulate the old reader with a model that only knows the v0.9.2 members.
        var path = Write(V09xJson);
        var loaded = ConfigStore.Load(path)!;
        var outPath = Path.Combine(_dir, "downgrade.json");
        ConfigStore.Save(loaded, outPath);

        using var doc = JsonDocument.Parse(File.ReadAllText(outPath));
        foreach (var name in new[] { "OllamaEndpoint", "UpdateIntervalMs", "PowerPricePerKwh", "Language",
                                     "Theme", "DefaultKeepAliveSeconds", "OverviewSlots_", "Backends",
                                     "DiagnosticGpuUtilizationHighPercent" })
            Assert.True(doc.RootElement.TryGetProperty(name, out _), $"member {name} missing after save");

        // Reading the saved file with a strict reader (no extension data, no lenient enums) must not throw.
        var strict = JsonSerializer.Deserialize<StrictAppConfig>(File.ReadAllText(outPath),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(strict);
        Assert.Equal(2000, strict!.UpdateIntervalMs);
        Assert.Single(strict.Backends);
    }

    /// <summary>Mimics the v0.9.2 model: only the members that version knows about.</summary>
    private sealed class StrictAppConfig
    {
        public string OllamaEndpoint { get; set; } = "";
        public int UpdateIntervalMs { get; set; }
        public double PowerPricePerKwh { get; set; }
        public string Language { get; set; } = "";
        public string Theme { get; set; } = "";
        public int DefaultKeepAliveSeconds { get; set; }
        public Dictionary<string, string?> OverviewSlots_ { get; set; } = new();
        public List<BackendEndpointConfig> Backends { get; set; } = new();
        public double DiagnosticGpuUtilizationHighPercent { get; set; }
    }
}
