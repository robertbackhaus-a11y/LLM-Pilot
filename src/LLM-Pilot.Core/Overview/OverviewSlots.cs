using LLM_Pilot.Core.Models;

namespace LLM_Pilot.Core.Overview;

/// <summary>
/// The fixed tiles of the compact status window and the metrics that may fill them.
/// Pattern taken from LuefterPilot.Core.Overview.OverviewSlots: the slot keys are stable,
/// the chosen metric is persisted in <see cref="AppConfig.OverviewSlots_"/>.
/// Telemetry is added by the hardware tasks; until then a slot reports "n/a".
/// </summary>
public static class OverviewSlots
{
    public const string Gpu = "gpu";
    public const string Vram = "vram";
    public const string Temperature = "temperature";
    public const string Power = "power";
    public const string Cpu = "cpu";
    public const string Ram = "ram";
    public const string Ollama = "ollama";

    public static IReadOnlyList<string> All { get; } = new[]
        { Gpu, Vram, Temperature, Power, Cpu, Ram, Ollama };

    public static string Label(string slot) => slot switch
    {
        Gpu => "GPU",
        Vram => "VRAM",
        Temperature => "Temp",
        Power => "Power",
        Cpu => "CPU",
        Ram => "RAM",
        Ollama => "Ollama",
        _ => slot,
    };

    /// <summary>Adds missing slots so every tile has a value; unknown slots are dropped.</summary>
    public static void Fill(AppConfig config)
    {
        foreach (var slot in All)
            if (!config.OverviewSlots_.ContainsKey(slot))
                config.OverviewSlots_[slot] = null;
        foreach (var stale in config.OverviewSlots_.Keys.Where(k => !All.Contains(k)).ToList())
            config.OverviewSlots_.Remove(stale);
    }
}
