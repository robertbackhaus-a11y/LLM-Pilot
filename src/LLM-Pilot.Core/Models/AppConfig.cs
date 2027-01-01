using System.Text.Json;
using System.Text.Json.Serialization;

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

    /// <summary>
    /// Unknown members of this entry (written by another version) are captured and written back unchanged,
    /// so saving this version never discards data a newer version stored.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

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

    /// <summary>MB01: configured backend type. "ollama" and "basalt" are supported; an unknown value is
    /// reported as N (BackendNotSupportedException) instead of being guessed. A v0.7.0 config file without this
    /// field keeps working - it defaults to "ollama" (migration, not data loss).</summary>
    public string BackendKind { get; set; } = LLM_Pilot.Core.Backends.BackendKinds.OllamaId;

    /// <summary>
    /// MB03: configurable list of backend endpoints. A v0.7.0 file has no such field; the list is then
    /// built from <see cref="OllamaEndpoint"/> on load (see ConfigStore.Sanitize), so an old file stays valid
    /// and no setting is lost. The list is never empty after sanitisation.
    /// </summary>
    public List<BackendEndpointConfig> Backends { get; set; } = new();

    /// <summary>Basalt installation folder (bin\basalt.exe, basalt_config.json) for the start button; empty = not set.</summary>
    public string BasaltFolder { get; set; } = "";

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

    /// <summary>Optional cheaper time window (two-rate tariff). Times are local "HH:mm" and may cross midnight.</summary>
    public bool OffPeakEnabled { get; set; }
    public double OffPeakPricePerKwh { get; set; } = 0.28;
    public string OffPeakStart { get; set; } = "22:00";
    public string OffPeakEnd { get; set; } = "06:00";

    /// <summary>Monthly budget in the configured currency; 0 = no budget.</summary>
    public double MonthlyBudget { get; set; }

    /// <summary>
    /// Whole-PC power from a metering plug in Home Assistant: base URL and entity id of a power sensor (W or
    /// kW). Empty = GPU only.
    /// </summary>
    public string HomeAssistantUrl { get; set; } = "";
    public string HomeAssistantEntity { get; set; } = "";
    /// <summary>Long-lived access token, encrypted for this Windows user (DPAPI). Never stored in clear text.</summary>
    public string HomeAssistantTokenProtected { get; set; } = "";

    /// <summary>Visible time window of the history charts, in minutes.</summary>
    public int ChartWindowMinutes { get; set; } = 5;

    /// <summary>Placement of the main window; null = centred with the default size.</summary>
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>EC03: persist the aggregated energy history across restarts (energy-history.json).</summary>
    public bool EnergyHistoryEnabled { get; set; } = true;

    /// <summary>EC03: how many days of persisted history are kept; 0 = keep everything.</summary>
    public int EnergyHistoryRetentionDays { get; set; } = 365;

    /// <summary>Compact status tiles: slot key -> selected metric id (see Overview.OverviewSlots).</summary>
    public Dictionary<string, string?> OverviewSlots_ { get; set; } = new();

    /// <summary>Keep hourly averages of all charted metrics across restarts (metric-history.json).</summary>
    public bool MetricHistoryEnabled { get; set; } = true;
    /// <summary>How many days of hourly averages are kept (1..730).</summary>
    public int MetricHistoryRetentionDays { get; set; } = 90;

    /// <summary>Show today's tokens of Claude Code and Codex, read from their session logs on this computer.</summary>
    public bool CloudTokensEnabled { get; set; } = true;

    /// <summary>Admin keys for the usage and costs at the provider, encrypted for this Windows user (DPAPI). Empty = not asked.</summary>
    public string AnthropicAdminKeyProtected { get; set; } = "";
    public string OpenAiAdminKeyProtected { get; set; } = "";
    /// <summary>The program is billed through an API key instead of a plan, so the provider's figures already contain it.</summary>
    public bool ClaudeCodeUsesApiKey { get; set; }
    public bool CodexUsesApiKey { get; set; }
    /// <summary>Also show API costs in <see cref="Currency"/>, at the daily rate of the European Central Bank.</summary>
    public bool ConvertApiCosts { get; set; } = true;
    /// <summary>Prepaid API credit as last entered; null = not shown.</summary>
    public LLM_Pilot.Core.Usage.ApiBalance? AnthropicBalance { get; set; }
    public LLM_Pilot.Core.Usage.ApiBalance? OpenAiBalance { get; set; }

    // ---- Windows notifications; the limits are the diagnostic thresholds below ----
    public bool AlertTemperature { get; set; } = true;
    public bool AlertVram { get; set; } = true;
    public bool AlertOutage { get; set; } = true;
    /// <summary>Only has an effect together with <see cref="MonthlyBudget"/>.</summary>
    public bool AlertBudget { get; set; } = true;
    /// <summary>Month, budget and level of the last budget notification, so that a restart does not repeat it.</summary>
    public string BudgetAlertShown { get; set; } = "";

    // ---- hint about a new version (one request to GitHub per day) ----
    public bool UpdateCheckEnabled { get; set; } = true;
    /// <summary>Version of the last notification, so that every version is reported once.</summary>
    public string UpdateNotified { get; set; } = "";

    // ---- v0.9.0 runtime diagnostics (DG02/DG03) ----
    /// <summary>Mean GPU utilisation over the window above which compute is called a bottleneck.</summary>
    public double DiagnosticGpuUtilizationHighPercent { get; set; } = 90;
    /// <summary>Mean memory-controller utilisation above which memory bandwidth is called a bottleneck.</summary>
    public double DiagnosticMemoryControllerHighPercent { get; set; } = 85;
    /// <summary>Mean VRAM usage above which VRAM pressure is reported.</summary>
    public double DiagnosticVramHighPercent { get; set; } = 90;
    /// <summary>Mean system RAM usage above which memory pressure is reported.</summary>
    public double DiagnosticRamHighPercent { get; set; } = 90;
    /// <summary>Mean GPU temperature above which thermal limiting is reported.</summary>
    public double DiagnosticTemperatureHighCelsius { get; set; } = 83;
    /// <summary>Length of the evaluation window in minutes (1..60).</summary>
    public int DiagnosticWindowMinutes { get; set; } = 5;
    /// <summary>Minimum number of observed samples a rule needs; below it the result is N.</summary>
    public int DiagnosticMinSamples { get; set; } = 30;
    /// <summary>A gap counts when consecutive samples are further apart than this many poll intervals.</summary>
    public int DiagnosticGapFactor { get; set; } = 3;

    // ---- v0.9.0 runtime diagnostics (DG04 model lifecycle / DG05 backend health) ----
    /// <summary>DG04/DG05: minimum number of observations a rule needs; below it the result is N.</summary>
    public int DiagnosticRuntimeMinSamples { get; set; } = 20;
    /// <summary>DG04/DG05: length of the evaluation window in minutes (1..240).</summary>
    public int DiagnosticRuntimeWindowMinutes { get; set; } = 15;
    /// <summary>DG04: observed load/unload transitions of one model in the window counted as thrashing.</summary>
    public int DiagnosticThrashingTransitions { get; set; } = 6;
    /// <summary>DG04: VRAM share above which a loaded model is flagged as possibly unused (suspected only).</summary>
    public double DiagnosticUnusedModelVramSharePercent { get; set; } = 90;
    /// <summary>DG05: availability of a single backend below which it is reported as failing.</summary>
    public double DiagnosticBackendAvailabilityLowPercent { get; set; } = 50;
    /// <summary>DG05: mean reported latency of a single backend above which it is reported as slow.</summary>
    public double DiagnosticBackendLatencyHighMs { get; set; } = 2000;

    // ---- v0.9.0 historical diagnostics (DG06) ----
    /// <summary>DG06: persist diagnostic state transitions across restarts (diagnostic-history.json).</summary>
    public bool DiagnosticHistoryEnabled { get; set; } = true;
    /// <summary>DG06: how many days of persisted transitions are kept; 0 = keep everything.</summary>
    public int DiagnosticHistoryRetentionDays { get; set; } = 30;
    /// <summary>DG06: upper bound of kept transitions (oldest closed ones are dropped first); 0 = unlimited.</summary>
    public int DiagnosticHistoryMaxTransitions { get; set; } = 2000;

    /// <summary>
    /// Forward/backward compatibility: every JSON member this version does not know (a setting added by a newer
    /// version, or a field of a v0.8.0/v0.9.x file) is captured here and written back unchanged by
    /// <see cref="LLM_Pilot.Core.Config.ConfigStore.Save"/>. Unknown members never abort the load and are never
    /// silently dropped, so a downgrade to an older version keeps reading the file it still understands.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
