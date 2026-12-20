namespace LLM_Pilot.Core.Models;

/// <summary>What the tray tooltip and the compact window headline show.</summary>
public enum TrayDisplayMode
{
    /// <summary>GPU utilisation in percent.</summary>
    GpuUtilization,
    /// <summary>VRAM used / total.</summary>
    Vram,
    /// <summary>GPU temperature.</summary>
    GpuTemperature,
    /// <summary>GPU power draw.</summary>
    GpuPower,
    /// <summary>Ollama reachability and loaded model count.</summary>
    OllamaStatus,
}

public enum ThemeMode { Dark, Light, System }

/// <summary>The complete persisted configuration, stored as JSON under %APPDATA%\LLM-Pilot.</summary>
public sealed class AppConfig
{
    /// <summary>Ollama REST endpoint, no trailing slash.</summary>
    public string OllamaEndpoint { get; set; } = "http://127.0.0.1:11434";

    /// <summary>Polling interval for hardware and Ollama in milliseconds.</summary>
    public int UpdateIntervalMs { get; set; } = 1000;

    /// <summary>Interval used while the dashboard is closed (reduced activity).</summary>
    public int BackgroundUpdateIntervalMs { get; set; } = 5000;

    public TrayDisplayMode TrayDisplay { get; set; } = TrayDisplayMode.GpuUtilization;
    public ThemeMode Theme { get; set; } = ThemeMode.Dark;
    public bool AutoStartEnabled { get; set; }

    /// <summary>UI language: "de" (Deutsch) or "en" (English); anything else falls back to English.</summary>
    public string Language { get; set; } = "en";

    public bool MinimizeToTray { get; set; } = true;
    public bool StartMinimized { get; set; }

    /// <summary>Electricity price per kWh in the configured currency.</summary>
    public double PowerPricePerKwh { get; set; } = 0.35;
    public string Currency { get; set; } = "EUR";

    /// <summary>Visible time window of the history charts, in minutes.</summary>
    public int ChartWindowMinutes { get; set; } = 5;

    /// <summary>Compact-window placement; null = centred.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }

    /// <summary>Compact status tiles: slot key -> selected metric id (see Overview.OverviewSlots).</summary>
    public Dictionary<string, string?> OverviewSlots_ { get; set; } = new();
}
