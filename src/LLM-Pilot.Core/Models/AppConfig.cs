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

/// <summary>Filter preset for the client connection table (UX03).</summary>
public enum ConnectionFilterPreset
{
    /// <summary>Show everything the Windows TCP table reports.</summary>
    All,
    /// <summary>Hide LLM-PILOT's own connections and non-established TCP states.</summary>
    Recommended,
    /// <summary>Only remote clients that are established.</summary>
    ExternalEstablishedOnly,
}

/// <summary>The complete persisted configuration, stored as JSON under %APPDATA%\LLM-Pilot.</summary>
/// <summary>
/// MB03: one configurable backend endpoint. Unknown backend types are kept as configured but resolve to
/// <c>BackendKind.Unknown</c> ("N"); they are never silently mapped onto Ollama.
/// </summary>
public sealed class BackendEndpointConfig
{
    /// <summary>Stable identifier, unique per list entry; used to attribute every value.</summary>
    public string Id { get; set; } = "";

    /// <summary>Label shown in the UI; empty falls back to the endpoint.</summary>
    public string Name { get; set; } = "";

    /// <summary>Backend type string ("ollama", ...). Anything else stays "N".</summary>
    public string Kind { get; set; } = LLM_Pilot.Core.Backends.BackendKinds.OllamaId;

    /// <summary>Base URL, no trailing slash.</summary>
    public string Endpoint { get; set; } = "";

    /// <summary>True when this endpoint is the one the dashboard/analytics currently use.</summary>
    public bool Active { get; set; }

    public BackendEndpointConfig Clone() => new()
    {
        Id = Id ?? "",
        Name = Name ?? "",
        Kind = Kind ?? "",
        Endpoint = Endpoint ?? "",
        Active = Active,
    };
}

public sealed class AppConfig
{
    /// <summary>Ollama REST endpoint, no trailing slash.</summary>
    public string OllamaEndpoint { get; set; } = "http://127.0.0.1:11434";

    /// <summary>MB01: configured backend type. Only "ollama" is supported in this version; an unknown value is
    /// reported as N (BackendNotSupportedException) instead of being guessed. A v0.7.0 config file without this
    /// field keeps working - it defaults to "ollama" (migration, not data loss).</summary>
    public string BackendKind { get; set; } = LLM_Pilot.Core.Backends.BackendKinds.OllamaId;

    /// <summary>
    /// MB03: configurable list of backend endpoints. A v0.7.0 file has no such field; the list is then
    /// built from <see cref="OllamaEndpoint"/> on load (see ConfigStore.Sanitize), so an old file stays valid
    /// and no setting is lost. The list is never empty after sanitisation.
    /// </summary>
    public List<BackendEndpointConfig> Backends { get; set; } = new();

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

    /// <summary>Default keep-alive used when a model is loaded from the dashboard, in seconds.</summary>
    public int DefaultKeepAliveSeconds { get; set; } = 300;

    /// <summary>Hide connections that belong to this application's own processes (UX03).</summary>
    public bool ShowOwnConnections { get; set; }

    /// <summary>Hide TCP connections that are no longer established (TimeWait/CloseWait, UX03).</summary>
    public bool ShowNonEstablishedConnections { get; set; }

    /// <summary>Connection filter preset offered in the settings window.</summary>
    public ConnectionFilterPreset ConnectionFilter { get; set; } = ConnectionFilterPreset.Recommended;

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

    /// <summary>EC03: persist the aggregated energy history across restarts (energy-history.json).</summary>
    public bool EnergyHistoryEnabled { get; set; } = true;

    /// <summary>EC03: how many days of persisted history are kept; 0 = keep everything.</summary>
    public int EnergyHistoryRetentionDays { get; set; } = 365;

    /// <summary>Compact status tiles: slot key -> selected metric id (see Overview.OverviewSlots).</summary>
    public Dictionary<string, string?> OverviewSlots_ { get; set; } = new();
}
