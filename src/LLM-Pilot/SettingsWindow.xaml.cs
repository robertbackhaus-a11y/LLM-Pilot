using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Models;
using LLM_Pilot.Core.Ollama;
using LLM_Pilot.Core.Usage;
using AppTheme = LLM_Pilot.Core.Models.ThemeMode;

namespace LLM_Pilot;

/// <summary>
/// Native settings dialog (UX02). It edits a clone of the running <see cref="AppConfig"/> and only
/// writes the file when the user presses Save. Changes that can be applied live are handed back
/// through <see cref="Applied"/> so the dashboard does not need a restart; start-up behaviour
/// (start minimized, minimize to tray, autostart) is documented as requiring a restart.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppConfig _working;
    private readonly AppConfig _source;
    private readonly bool _autostartAvailable;

    /// <summary>Raised after a successful save with the saved configuration (already persisted).</summary>
    public event Action<AppConfig>? Applied;

    public SettingsWindow(AppConfig source)
    {
        InitializeComponent();
        _source = source;
        _working = ConfigStore.Clone(source);
        // Gate on writability of the HKCU Run key, not on "an entry already exists":
        // IsEnabled() is false on a first run, which used to disable the option for good.
        try { _autostartAvailable = AutoStart.IsAvailable(); } catch { _autostartAvailable = false; }
        LoadValues();
        Title = Strings.Get("Settings");
        VersionText.Text = "LLM-PILOT v" + typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3);
        // The visual tree does not exist before the first layout; translating here in the constructor found nothing.
        Loaded += (_, _) => Strings.Apply(this);
        WindowTheme.Apply(this, _working.Theme);
    }

    private void LoadValues()
    {
        ConfigStore.MigrateBackends(_working);   // MB03: idempotent migration of the legacy endpoint
        BackendsGrid.ItemsSource = new System.Collections.ObjectModel.ObservableCollection<BackendEndpointConfig>(_working.Backends.Select(b => b.Clone()));
        BasaltFolderBox.Text = _working.BasaltFolder;
        KeepAliveBox.Text = FormatKeepAlive(_working.DefaultKeepAliveSeconds);
        UpdateIntervalBox.Text = _working.UpdateIntervalMs.ToString(CultureInfo.InvariantCulture);
        BackgroundIntervalBox.Text = _working.BackgroundUpdateIntervalMs.ToString(CultureInfo.InvariantCulture);
        PriceBox.Text = LLM_Pilot.Core.Formatting.Format.Number(_working.PowerPricePerKwh, "0.####");
        EnergyHistoryEnabledCheck.IsChecked = _working.EnergyHistoryEnabled;
        BudgetBox.Text = LLM_Pilot.Core.Formatting.Format.Number(_working.MonthlyBudget, "0.##");
        OffPeakCheck.IsChecked = _working.OffPeakEnabled;
        OffPeakPriceBox.Text = LLM_Pilot.Core.Formatting.Format.Number(_working.OffPeakPricePerKwh, "0.####");
        OffPeakStartBox.Text = _working.OffPeakStart;
        OffPeakEndBox.Text = _working.OffPeakEnd;
        HomeAssistantUrlBox.Text = _working.HomeAssistantUrl;
        HomeAssistantEntityBox.Text = _working.HomeAssistantEntity;
        EnergyHistoryRetentionBox.Text = _working.EnergyHistoryRetentionDays.ToString(CultureInfo.InvariantCulture);
        AlertTemperatureCheck.IsChecked = _working.AlertTemperature;
        AlertVramCheck.IsChecked = _working.AlertVram;
        AlertOutageCheck.IsChecked = _working.AlertOutage;
        AlertBudgetCheck.IsChecked = _working.AlertBudget;
        TemperatureLimitBox.Text = LLM_Pilot.Core.Formatting.Format.Number(_working.DiagnosticTemperatureHighCelsius, "0.#");
        VramLimitBox.Text = LLM_Pilot.Core.Formatting.Format.Number(_working.DiagnosticVramHighPercent, "0.#");
        ShowOwnConnectionsCheck.IsChecked = _working.ShowOwnConnections;
        ShowNonEstablishedCheck.IsChecked = _working.ShowNonEstablishedConnections;
        StartMinimizedCheck.IsChecked = _working.StartMinimized;
        UpdateCheckCheck.IsChecked = _working.UpdateCheckEnabled;
        CloudTokensCheck.IsChecked = _working.CloudTokensEnabled;
        ClaudeCodeApiCheck.IsChecked = _working.ClaudeCodeUsesApiKey;
        CodexApiCheck.IsChecked = _working.CodexUsesApiKey;
        ConvertCostsCheck.IsChecked = _working.ConvertApiCosts;
        RemoveAnthropicButton.IsEnabled = _working.AnthropicAdminKeyProtected.Length > 0;
        RemoveOpenAiButton.IsEnabled = _working.OpenAiAdminKeyProtected.Length > 0;
        MinimizeToTrayCheck.IsChecked = _working.MinimizeToTray;
        AutoStartCheck.IsChecked = AutoStart.IsEnabled(); // the installer writes the entry as well
        AutoStartCheck.IsEnabled = _autostartAvailable;

        Fill(ChartWindowBox, _working.ChartWindowMinutes, LLM_Pilot.Core.Metrics.ChartWindows.Minutes
            .Select(m => (m, m.ToString(CultureInfo.InvariantCulture))).ToArray());
        Fill(LanguageBox, string.Equals(_working.Language, "de", StringComparison.OrdinalIgnoreCase) ? "de" : "en",
            ("de", "Deutsch"), ("en", "English"));
        Fill(ThemeBox, _working.Theme,
            (AppTheme.Dark, Strings.Get("Dark")),
            (AppTheme.Light, Strings.Get("Light")),
            (AppTheme.System, Strings.Get("Same as Windows")));
        Fill(TrayDisplayBox, _working.TrayDisplay,
            (TrayDisplayMode.GpuUtilization, Strings.Get("GPU utilisation")),
            (TrayDisplayMode.Vram, Strings.Get("VRAM used")),
            (TrayDisplayMode.GpuTemperature, Strings.Get("GPU temperature")),
            (TrayDisplayMode.GpuPower, Strings.Get("GPU power")),
            (TrayDisplayMode.OllamaStatus, Strings.Get("Backend status")));
        Fill(FilterPresetBox, _working.ConnectionFilter,
            (ConnectionFilterPreset.All, Strings.Get("All connections")),
            (ConnectionFilterPreset.Recommended, Strings.Get("Recommended (no own or inactive)")),
            (ConnectionFilterPreset.ExternalEstablishedOnly, Strings.Get("External, established only")));

        // A code from the configuration file that is not in the list stays selectable.
        var currencies = new[] { "EUR", "CHF", "USD", "GBP", "SEK", "NOK", "DKK", "PLN", "CZK" };
        CurrencyBox.ItemsSource = currencies.Contains(_working.Currency) ? currencies : currencies.Prepend(_working.Currency).ToArray();
        CurrencyBox.SelectedItem = _working.Currency;
    }

    /// <summary>
    /// Fills a drop-down with translated labels and keeps the values in Tag. The items are plain strings on purpose:
    /// for other objects WPF creates a text that takes the theme's text colour and ignores the marked entry's white.
    /// </summary>
    private static void Fill<T>(ComboBox box, T selected, params (T Value, string Text)[] choices)
    {
        box.Tag = choices.Select(c => c.Value).ToArray();
        box.ItemsSource = choices.Select(c => c.Text).ToArray();
        box.SelectedIndex = Math.Max(0, Array.FindIndex(choices, c => Equals(c.Value, selected)));
    }

    private static T Selected<T>(ComboBox box, T fallback)
        => box.Tag is T[] values && box.SelectedIndex >= 0 ? values[box.SelectedIndex] : fallback;

    /// <summary>The marked row; without a mark the active one, or the first.</summary>
    private BackendEndpointConfig? BackendToTest()
    {
        if (BackendsGrid.SelectedItem is BackendEndpointConfig marked) return marked;
        var rows = BackendsGrid.Items.OfType<BackendEndpointConfig>().ToList();
        return rows.FirstOrDefault(b => b.Active) ?? rows.FirstOrDefault();
    }

    /// <summary>MB03: write the grid back into the working configuration, keeping exactly one active entry.</summary>
    private void CollectBackends()
    {
        if (BackendsGrid.ItemsSource is not System.Collections.IEnumerable rows) return;
        var list = new System.Collections.Generic.List<BackendEndpointConfig>();
        foreach (var item in rows) if (item is BackendEndpointConfig b) list.Add(b);
        _working.Backends = list;
        ConfigStore.MigrateBackends(_working);   // drops empty/duplicate endpoints, guarantees one active entry
    }

    private void AddBackend_Click(object sender, RoutedEventArgs e)
    {
        if (BackendsGrid.ItemsSource is not System.Collections.ObjectModel.ObservableCollection<BackendEndpointConfig> rows) return;
        var kind = (string)((FrameworkElement)sender).Tag;
        var endpoint = kind == LLM_Pilot.Core.Backends.BackendKinds.BasaltId ? LLM_Pilot.Core.Basalt.BasaltClient.DefaultEndpoint : "http://127.0.0.1:11434";
        if (rows.Any(r => string.Equals(r.Endpoint.Trim().TrimEnd('/'), endpoint, StringComparison.OrdinalIgnoreCase))) endpoint = ""; // a second server needs its own address
        var entry = new BackendEndpointConfig { Id = "", Name = "", Kind = kind, Endpoint = endpoint, Active = rows.Count == 0 };
        rows.Add(entry);
        BackendsGrid.SelectedItem = entry;
    }

    private void BasaltFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Strings.Get("Basalt folder, for starting the server (contains bin\\basalt.exe and basalt_config.json)") };
        if (System.IO.Directory.Exists(BasaltFolderBox.Text)) dialog.InitialDirectory = BasaltFolderBox.Text;
        if (dialog.ShowDialog(this) == true) BasaltFolderBox.Text = dialog.FolderName;
    }

    private void RemoveBackend_Click(object sender, RoutedEventArgs e)
    {
        if (BackendsGrid.ItemsSource is not System.Collections.ObjectModel.ObservableCollection<BackendEndpointConfig> rows) return;
        var selected = BackendsGrid.SelectedItem as BackendEndpointConfig;
        if (selected is null) { ConnectionTestText.Text = Strings.Get("Select a backend first"); return; }
        BackendsGrid.CommitEdit(DataGridEditingUnit.Row, true);
        var wasActive = selected.Active;
        var index = rows.IndexOf(selected);
        rows.Remove(selected);
        if (rows.Count > 0 && wasActive) rows[Math.Clamp(index, 0, rows.Count - 1)].Active = true;
        if (rows.Count > 0 && !rows.Any(r => r.Active)) rows[0].Active = true;
        BackendsGrid.Items.Refresh(); // the entries do not report the changed mark themselves
    }

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        var backend = BackendToTest();
        var endpoint = backend?.Endpoint.Trim() ?? "";
        if (endpoint.Length == 0) { ConnectionTestText.Text = Strings.Get("Endpoint required"); return; }
        if (!LLM_Pilot.Core.Backends.BackendFactory.IsSupported(backend!.Kind))
        {
            ConnectionTestText.Text = Strings.Get("{0} is not supported", backend.Kind);
            return;
        }
        TestButton.IsEnabled = false;
        ConnectionTestText.Text = Strings.Get("Testing connection...") + " " + endpoint;
        LLM_Pilot.Core.Ollama.OllamaStatus status;
        try
        {
            status = await System.Threading.Tasks.Task.Run(() =>
            {
                using var client = LLM_Pilot.Core.Backends.BackendFactory.CreateClient(backend.Kind, endpoint, TimeSpan.FromSeconds(5));
                return client.ProbeAsync().GetAwaiter().GetResult();
            });
        }
        catch (Exception ex)
        {
            ConnectionTestText.Text = $"{endpoint} - {Strings.Get("Connection failed")}: {ex.Message}";
            TestButton.IsEnabled = true;
            return;
        }
        TestButton.IsEnabled = true;
        ConnectionTestText.Text = status.State != OllamaState.Online
            ? $"{endpoint} - {Strings.Get("Connection failed")}: {Strings.Message(status.Error)}"
            : $"{endpoint} - {Strings.Get("Connection ok")}: {LLM_Pilot.Core.Backends.BackendKinds.Describe(LLM_Pilot.Core.Backends.BackendKinds.Resolve(backend.Kind))} {status.Version}";
    }

    /// <summary>Reads the sensor once with the values in the form, without saving them.</summary>
    private async void TestPowerMeter_Click(object sender, RoutedEventArgs e)
    {
        var url = HomeAssistantUrlBox.Text.Trim().TrimEnd('/');
        var token = HomeAssistantTokenBox.Password.Trim();
        if (token.Length == 0 && string.Equals(url, _working.HomeAssistantUrl, StringComparison.OrdinalIgnoreCase))
            token = TokenProtector.Unprotect(_working.HomeAssistantTokenProtected);
        if (token.Length == 0) { PowerMeterTestText.Text = Strings.Get("access token missing"); return; }
        TestPowerMeterButton.IsEnabled = false;
        try
        {
            using var meter = new HomeAssistantPowerMeter(url, HomeAssistantEntityBox.Text, token);
            var reading = await meter.ReadAsync();
            PowerMeterTestText.Text = reading.Error is string error ? Strings.Message(error) : Strings.Get("Connection ok") + ": " + Fmt.Watts(reading.Watts);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException) { PowerMeterTestText.Text = Strings.Message(ex.Message); }
        finally { TestPowerMeterButton.IsEnabled = true; }
    }

    private static UsageProvider ProviderOf(object sender) => Enum.Parse<UsageProvider>((string)((FrameworkElement)sender).Tag);

    /// <summary>Asks the provider once with the key in the form, or with the stored one, without saving anything.</summary>
    private async void TestProvider_Click(object sender, RoutedEventArgs e)
    {
        var provider = ProviderOf(sender);
        var (box, stored) = provider == UsageProvider.Anthropic ? (AnthropicKeyBox, _working.AnthropicAdminKeyProtected) : (OpenAiKeyBox, _working.OpenAiAdminKeyProtected);
        var name = provider == UsageProvider.Anthropic ? "Anthropic" : "OpenAI";
        var key = box.Password.Trim().Length > 0 ? box.Password : TokenProtector.Unprotect(stored);
        if (key.Trim().Length == 0) { ProviderTestText.Text = $"{name}: {Strings.Get("admin key missing")}"; return; }
        var button = (Button)sender;
        button.IsEnabled = false;
        ProviderTestText.Text = $"{name}: {Strings.Get("reading the usage...")}";
        try
        {
            using var client = ProviderUsageClient.Create(provider, key);
            var now = DateTimeOffset.Now;
            var usage = await client.ReadAsync(UsageTable.Earliest(DateOnly.FromDateTime(now.UtcDateTime)), now);
            ProviderTestText.Text = $"{name}: {Strings.Get("Connection ok")} · {Strings.Get("{0} API keys with usage this month", usage.Rows.Where(r => r.Program.Length > 0 && !r.Program.StartsWith(UsageTable.ProjectPrefix, StringComparison.Ordinal)).Select(r => r.Program).Distinct().Count())}";
        }
        catch (ProviderUsageException ex) { ProviderTestText.Text = $"{name}: {Strings.Message(ex.Message)}"; }
        finally { button.IsEnabled = true; }
    }

    private void RemoveProviderKey_Click(object sender, RoutedEventArgs e)
    {
        if (ProviderOf(sender) == UsageProvider.Anthropic) { _working.AnthropicAdminKeyProtected = ""; AnthropicKeyBox.Clear(); }
        else { _working.OpenAiAdminKeyProtected = ""; OpenAiKeyBox.Clear(); }
        ((Button)sender).IsEnabled = false;
        ProviderTestText.Text = Strings.Get("The key is removed when you save. Delete it at the provider as well if you no longer need it.");
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var errors = Validate();
        if (errors.Count > 0)
        {
            StatusText.Text = string.Join(" · ", errors);
            return;
        }

        CollectBackends();
        _working.BasaltFolder = BasaltFolderBox.Text;
        _working.DefaultKeepAliveSeconds = ParseKeepAliveSeconds(KeepAliveBox.Text);
        _working.UpdateIntervalMs = int.TryParse(UpdateIntervalBox.Text.Trim(), out var ui) ? ui : _working.UpdateIntervalMs;
        _working.BackgroundUpdateIntervalMs = int.TryParse(BackgroundIntervalBox.Text.Trim(), out var bg) ? bg : _working.BackgroundUpdateIntervalMs;
        _working.ChartWindowMinutes = Selected(ChartWindowBox, _working.ChartWindowMinutes);
        _working.ShowOwnConnections = ShowOwnConnectionsCheck.IsChecked == true;
        _working.ShowNonEstablishedConnections = ShowNonEstablishedCheck.IsChecked == true;
        _working.ConnectionFilter = Selected(FilterPresetBox, _working.ConnectionFilter);
        _working.Language = Selected(LanguageBox, _working.Language);
        _working.Theme = Selected(ThemeBox, _working.Theme);
        _working.TrayDisplay = Selected(TrayDisplayBox, _working.TrayDisplay);
        // EC05: the price is a user-editable setting; it must be written back, not only validated.
        _working.PowerPricePerKwh = ParsePrice(PriceBox.Text, _working.PowerPricePerKwh);
        _working.MonthlyBudget = ParsePrice(BudgetBox.Text, _working.MonthlyBudget);
        _working.AlertTemperature = AlertTemperatureCheck.IsChecked == true;
        _working.AlertVram = AlertVramCheck.IsChecked == true;
        _working.AlertOutage = AlertOutageCheck.IsChecked == true;
        _working.AlertBudget = AlertBudgetCheck.IsChecked == true;
        _working.DiagnosticTemperatureHighCelsius = ParsePrice(TemperatureLimitBox.Text, _working.DiagnosticTemperatureHighCelsius);
        _working.DiagnosticVramHighPercent = ParsePrice(VramLimitBox.Text, _working.DiagnosticVramHighPercent);
        _working.OffPeakEnabled = OffPeakCheck.IsChecked == true;
        _working.OffPeakPricePerKwh = ParsePrice(OffPeakPriceBox.Text, _working.OffPeakPricePerKwh);
        _working.OffPeakStart = OffPeakStartBox.Text.Trim();
        _working.OffPeakEnd = OffPeakEndBox.Text.Trim();
        var url = HomeAssistantUrlBox.Text.Trim().TrimEnd('/');
        // A stored token belongs to its address and is never sent to another one.
        if (HomeAssistantTokenBox.Password.Trim().Length > 0) _working.HomeAssistantTokenProtected = TokenProtector.Protect(HomeAssistantTokenBox.Password);
        else if (!string.Equals(url, _working.HomeAssistantUrl, StringComparison.OrdinalIgnoreCase)) _working.HomeAssistantTokenProtected = "";
        _working.HomeAssistantUrl = url;
        _working.HomeAssistantEntity = HomeAssistantEntityBox.Text.Trim();
        _working.Currency = CurrencyBox.SelectedItem as string ?? _working.Currency;
        _working.EnergyHistoryEnabled = EnergyHistoryEnabledCheck.IsChecked == true;
        if (int.TryParse(EnergyHistoryRetentionBox.Text.Trim(), out var retention))
            _working.EnergyHistoryRetentionDays = retention;
        _working.StartMinimized = StartMinimizedCheck.IsChecked == true;
        _working.UpdateCheckEnabled = UpdateCheckCheck.IsChecked == true;
        _working.CloudTokensEnabled = CloudTokensCheck.IsChecked == true;
        if (AnthropicKeyBox.Password.Trim().Length > 0) _working.AnthropicAdminKeyProtected = TokenProtector.Protect(AnthropicKeyBox.Password);
        if (OpenAiKeyBox.Password.Trim().Length > 0) _working.OpenAiAdminKeyProtected = TokenProtector.Protect(OpenAiKeyBox.Password);
        _working.ClaudeCodeUsesApiKey = ClaudeCodeApiCheck.IsChecked == true;
        _working.CodexUsesApiKey = CodexApiCheck.IsChecked == true;
        _working.ConvertApiCosts = ConvertCostsCheck.IsChecked == true;
        _working.MinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        if (_autostartAvailable) _working.AutoStartEnabled = AutoStartCheck.IsChecked == true;

        ConfigStore.Sanitize(_working);
        // Copy the validated values back into the configuration the application is running with.
        ConfigStore.CopyInto(_working, _source);

        try { ConfigStore.Save(_source, ConfigStore.DefaultPath); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            StatusText.Text = Strings.Get("Settings could not be saved: {0}", Strings.Message(ex.Message));
            return;
        }
        if (_autostartAvailable)
        {
            try { AutoStart.Set(_working.AutoStartEnabled); } catch { }
        }
        Applied?.Invoke(_source);
        DialogResult = true;
    }

    private System.Collections.Generic.List<string> Validate()
    {
        var errors = new System.Collections.Generic.List<string>();
        CollectBackends();
        if (_working.Backends.Count == 0 || _working.Backends.All(b => b.Endpoint.Trim().Length == 0))
            errors.Add(Strings.Get("Endpoint required"));
        if (!int.TryParse(UpdateIntervalBox.Text.Trim(), out var ui) || ui < 250 || ui > 60000)
            errors.Add(Strings.Get("Update interval must be 250-60000 ms"));
        if (!int.TryParse(BackgroundIntervalBox.Text.Trim(), out var bg) || bg < 500 || bg > 120000)
            errors.Add(Strings.Get("Background interval must be 500-120000 ms"));
        if (!TryParsePrice(PriceBox.Text, out var price) || price < 0)
            errors.Add(Strings.Get("Price must be a non-negative number"));
        else if (price > LLM_Pilot.Core.Metrics.PriceText.ImplausiblePerKwh && !_highPriceConfirmed)
        {
            // Shown once: a second click on Save accepts the value.
            _highPriceConfirmed = true;
            errors.Add(Strings.Get("{0} per kWh is unusually high. Click Save again to keep it.", price));
        }
        if (!TryParsePrice(BudgetBox.Text, out var budget) || budget < 0)
            errors.Add(Strings.Get("Budget must be a non-negative number"));
        if (!TryParsePrice(TemperatureLimitBox.Text, out var temperature) || temperature < 40 || temperature > 110)
            errors.Add(Strings.Get("Temperature limit must be 40-110 °C"));
        if (!TryParsePrice(VramLimitBox.Text, out var vram) || vram < 10 || vram > 100)
            errors.Add(Strings.Get("VRAM limit must be 10-100 %"));
        if (OffPeakCheck.IsChecked == true && (!TryParsePrice(OffPeakPriceBox.Text, out var night) || night < 0
            || !LLM_Pilot.Core.Metrics.Tariff.TryParseTime(OffPeakStartBox.Text, out _)
            || !LLM_Pilot.Core.Metrics.Tariff.TryParseTime(OffPeakEndBox.Text, out _)))
            errors.Add(Strings.Get("Night rate needs a price and times such as 22:00"));
        if (!int.TryParse(EnergyHistoryRetentionBox.Text.Trim(), out var retention) || retention < 0 || retention > 36500)
            errors.Add(Strings.Get("Energy history retention must be 0-36500 days"));
        return errors;
    }

    /// <summary>
    /// EC05: parses the price field tolerating both the invariant and the current culture decimal
    /// separator ("0.35" and "0,35"), so a German user's input is not silently rejected.
    /// </summary>
    private static bool TryParsePrice(string? text, out double price)
        => LLM_Pilot.Core.Metrics.PriceText.TryParse(text, out price);

    private bool _highPriceConfirmed;

    /// <summary>EC05: the parsed price, or <paramref name="fallback"/> when the field holds no valid value.</summary>
    private static double ParsePrice(string? text, double fallback)
        => TryParsePrice(text, out var price) && price >= 0 ? price : fallback;

    private static string FormatKeepAlive(int seconds)
    {
        if (seconds <= 0) return "0";
        if (seconds % 3600 == 0) return (seconds / 3600) + "h";
        if (seconds % 60 == 0) return (seconds / 60) + "m";
        return seconds + "s";
    }

    private static int ParseKeepAliveSeconds(string text)
    {
        var value = (text ?? "").Trim().ToLowerInvariant();
        if (value.Length == 0) return 300;
        try
        {
            if (value.EndsWith("h")) return (int)Math.Clamp(double.Parse(value.TrimEnd('h')) * 3600, 0, 7 * 24 * 3600);
            if (value.EndsWith("m")) return (int)Math.Clamp(double.Parse(value.TrimEnd('m')) * 60, 0, 7 * 24 * 3600);
            if (value.EndsWith("s")) return (int)Math.Clamp(double.Parse(value.TrimEnd('s')), 0, 7 * 24 * 3600);
            return (int)Math.Clamp(double.Parse(value), 0, 7 * 24 * 3600);
        }
        catch { return 300; }
    }
}
