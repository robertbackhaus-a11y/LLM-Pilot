using System;
using System.IO;
using System.Linq;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Models;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>A file that is locked while the application starts must survive the next save.</summary>
public sealed class JsonFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("llm-pilot-json").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string PathOf(string name) => Path.Combine(_folder, name);

    private static FileStream Lock(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public void A_locked_history_is_not_replaced_by_an_empty_one()
    {
        var path = PathOf("energy.json");
        var document = new EnergyHistoryDocument { Entries = { new EnergyHistoryEntry { Key = "2026-12", EnergyWh = 5 } } };
        EnergyHistoryStore.Save(document, path);

        EnergyHistoryDocument read;
        using (Lock(path)) read = EnergyHistoryStore.Load(path);
        Assert.Empty(read.Entries);
        Assert.Contains("energy.json", JsonFile.Protected);
        Assert.Throws<IOException>(() => EnergyHistoryStore.Save(read, path));

        // The next start reads the file again and may save it.
        Assert.Single(EnergyHistoryStore.Load(path).Entries);
        Assert.DoesNotContain("energy.json", JsonFile.Protected);
        EnergyHistoryStore.Save(document, path);
    }

    [Fact]
    public void A_locked_configuration_is_not_replaced_by_the_defaults()
    {
        var path = PathOf("config.json");
        ConfigStore.Save(new AppConfig { PowerPricePerKwh = 0.42 }, path);
        using (Lock(path)) Assert.Null(ConfigStore.Load(path));
        Assert.Throws<IOException>(() => ConfigStore.Save(new AppConfig(), path));
        Assert.Equal(0.42, ConfigStore.Load(path)!.PowerPricePerKwh);
    }

    [Fact]
    public async Task A_short_lock_is_waited_for()
    {
        var path = PathOf("short.json");
        ConfigStore.Save(new AppConfig { PowerPricePerKwh = 0.42 }, path);
        var held = Lock(path);
        var release = Task.Run(async () => { await Task.Delay(250); held.Dispose(); });
        Assert.Equal(0.42, ConfigStore.Load(path)!.PowerPricePerKwh);
        await release;
    }
}
