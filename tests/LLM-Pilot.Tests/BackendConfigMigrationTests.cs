using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// MB03: "Ollama" becomes "Backends". These tests pin the migration contract:
/// a v0.7.0 config file stays valid, no setting is lost, unknown fields are
/// ignored without an exception, unknown backend types resolve to N.
/// </summary>
public class BackendConfigMigrationTests
{
    private const string V070Json = """
    {
      "OllamaEndpoint": "http://127.0.0.1:11434",
      "BackendKind": "ollama",
      "DefaultKeepAliveSeconds": 900,
      "UpdateIntervalMs": 1500,
      "PowerPricePerKwh": 0.35,
      "EnergyHistoryRetentionDays": 30,
      "OverviewSlots_": { "gpu": "1", "ram": null },
      "Theme": "dark",
      "Language": "de",
      "SomeFieldFromTheFuture": { "nested": true }
    }
    """;

    private static AppConfig Load(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "llmpilot-mb03-" + Guid.NewGuid().ToString("N") + ".json");
        try { File.WriteAllText(path, json); return ConfigStore.Load(path) ?? throw new InvalidOperationException("load failed"); }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void LegacyV070Config_MigratesWithoutLosingSettings()
    {
        var c = Load(V070Json);

        // Migration filled the backend list from the legacy endpoint.
        Assert.Single(c.Backends);
        Assert.Equal("http://127.0.0.1:11434", c.Backends[0].Endpoint);
        Assert.True(c.Backends[0].Active);
        Assert.Equal(BackendKinds.OllamaId, c.Backends[0].Kind);
        Assert.Equal("127.0.0.1:11434", c.Backends[0].Id);

        // No setting was lost.
        Assert.Equal("http://127.0.0.1:11434", c.OllamaEndpoint);
        Assert.Equal(900, c.DefaultKeepAliveSeconds);
        Assert.Equal(1500, c.UpdateIntervalMs);
        Assert.Equal(0.35, c.PowerPricePerKwh, 6);
        Assert.Equal(30, c.EnergyHistoryRetentionDays);
        Assert.Equal("de", c.Language);
        Assert.NotNull(c.OverviewSlots_);
        Assert.Contains("gpu", c.OverviewSlots_.Keys);
    }

    [Fact]
    public void Migration_IsIdempotent_AndKeepsExactlyOneActiveBackend()
    {
        var c = Load(V070Json);
        var first = JsonSerializer.Serialize(c.Backends);
        ConfigStore.MigrateBackends(c);
        ConfigStore.MigrateBackends(c);
        Assert.Equal(first, JsonSerializer.Serialize(c.Backends));
        Assert.Single(c.Backends.Where(b => b.Active));

        // Adding a second endpoint keeps both, with exactly one active.
        c.Backends.Add(new BackendEndpointConfig { Kind = BackendKinds.OllamaId, Endpoint = "http://127.0.0.1:11435" });
        ConfigStore.MigrateBackends(c);
        Assert.Equal(2, c.Backends.Count);
        Assert.Single(c.Backends.Where(b => b.Active));
        Assert.Equal("http://127.0.0.1:11434", c.OllamaEndpoint);   // active entry is mirrored
    }

    [Fact]
    public void UnknownFields_AreIgnoredWithoutException_AndEmptyOrDuplicateEndpointsAreDropped()
    {
        var json = """
        {
          "OllamaEndpoint": "http://127.0.0.1:11434",
          "Backends": [
            { "Id": "", "Name": "main", "Kind": "ollama", "Endpoint": "http://127.0.0.1:11434/", "Active": true },
            { "Name": "dup", "Kind": "ollama", "Endpoint": "http://127.0.0.1:11434", "Active": false },
            { "Name": "blank", "Kind": "ollama", "Endpoint": "   ", "Active": false },
            { "Name": "extra", "Kind": "ollama", "Endpoint": "http://127.0.0.1:11435", "Active": false, "Unknown": 42 }
          ],
          "UnknownTopLevel": "kept-ignored"
        }
        """;
        var c = Load(json);

        Assert.Equal(2, c.Backends.Count);                          // duplicate and blank dropped
        Assert.DoesNotContain(c.Backends, b => b.Name == "blank");
        Assert.All(c.Backends, b => Assert.False(string.IsNullOrWhiteSpace(b.Id)));
        Assert.Single(c.Backends.Where(b => b.Active));
    }

    [Fact]
    public void UnknownBackendKind_ResolvesToUnknown_NeverServedByOllama()
    {
        var c = Load("""
        {
          "Backends": [ { "Name": "future", "Kind": "vllm", "Endpoint": "http://127.0.0.1:8000", "Active": true } ]
        }
        """
        );
        Assert.Equal("vllm", c.Backends[0].Kind);                     // kept as configured, not rewritten
        Assert.Equal(BackendKind.Unknown, BackendKinds.Resolve(c.Backends[0].Kind));
        Assert.False(BackendFactory.IsSupported(c.Backends[0].Kind));
        Assert.Throws<BackendNotSupportedException>(() => BackendFactory.Create(c.Backends[0].Kind, c.Backends[0].Endpoint, TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void BackendId_AttributesEveryValueToItsBackend()
    {
        Assert.Equal("127.0.0.1:11434", BackendIds.FromEndpoint("http://127.0.0.1:11434"));
        Assert.NotEqual(BackendIds.FromEndpoint("http://127.0.0.1:11434"), BackendIds.FromEndpoint("http://127.0.0.1:11435"));
    }
}
