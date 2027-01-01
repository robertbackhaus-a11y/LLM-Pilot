using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LLM_Pilot.Core.Hardware;
using LLM_Pilot.Core.Metrics;
using LLM_Pilot.Core.Ollama;
using LLM_Pilot.Core.Usage;
using Format = LLM_Pilot.Core.Formatting.Format;

namespace LLM_Pilot;

/// <summary>One line of a usage table as shown. Records compare by value, so an unchanged table is not redrawn.</summary>
public sealed record UsageTableRow(string Group, bool IsDetail, bool IsTotal, string Name, string Input, string Output, string Cache, string Cost, string Converted);

/// <summary>
/// Tokens and costs by source: the tiles of the overview and the tabs "Local", "Anthropic" and "OpenAI" below
/// "Energy &amp; Costs". The local figures, the figures of a provider and those of the logs stay separate, because a
/// program that uses an API key appears both in its log and at the provider.
/// </summary>
public partial class MainWindow
{
    private enum UsageTab { Energy, Local, Anthropic, OpenAi }

    private static readonly TimeSpan CloudTokenInterval = TimeSpan.FromSeconds(30);
    private LocalTokenLog _localTokens = new();
    private readonly OllamaModelNames _modelNames = new();
    private CloudTokenReader? _cloudReader;
    private CloudTokens? _cloudTokens;
    private DateTimeOffset _cloudTokensAt;
    private bool _cloudTokensReading;

    private readonly Dictionary<UsageProvider, (string Key, ProviderUsageMonitor? Monitor)> _usageMonitors = new();
    private readonly ExchangeRateMonitor _rates = new();
    private UsageTab _usageTab = UsageTab.Energy;
    private UsageRange _usageRange = UsageRange.Today;
    private UsageGrouping _usageGrouping = UsageGrouping.Program;
    /// <summary>Grouping to return to after the view of all months.</summary>
    private UsageGrouping? _groupingBeforeAll;
    /// <summary>Opened groups, with the table they belong to.</summary>
    private readonly HashSet<(DataGrid Grid, string Group)> _openGroups = new();

    // ---- sources ----------------------------------------------------------------------

    /// <summary>Adds what the model runners have processed since the last observation. Called on the sampling thread.</summary>
    private void CountLocalTokens(HostSnapshot snapshot)
    {
        if (snapshot.Activity.Busy is null) return;
        _localTokens.Add(0, 0, snapshot.Timestamp);
        if (snapshot.Activity.NewTokensByRunner.Count == 0) return;
        var loaded = _ollama.Latest.Loaded.Select(m => m.DisplayName).ToList();
        foreach (var (pid, prompt, generated) in snapshot.Activity.NewTokensByRunner)
        {
            var model = _modelNames.Find(snapshot.ModelPaths.GetValueOrDefault(pid), loaded) ?? (loaded.Count == 1 ? loaded[0] : null);
            _localTokens.Add(prompt, generated, snapshot.Timestamp, BackendName, model);
        }
    }

    /// <summary>Counts an own request only where the runner activity cannot be observed; otherwise it is in there already.</summary>
    private void CountOwnTokens(InferenceResult result)
    {
        if (result.Success && _host.Latest.Activity.Busy is null)
            _localTokens.Add(result.PromptEvalCount, result.EvalCount, DateTimeOffset.Now, BackendName, result.Model);
    }

    /// <summary>Starts or ends the queries at the providers, at start and after a change of the settings.</summary>
    private void ApplyUsageSettings()
    {
        Apply(UsageProvider.Anthropic, _config.AnthropicAdminKeyProtected);
        Apply(UsageProvider.OpenAi, _config.OpenAiAdminKeyProtected);

        void Apply(UsageProvider provider, string stored)
        {
            var known = _usageMonitors.TryGetValue(provider, out var current);
            if (known && current.Key == stored) return;
            current.Monitor?.Dispose();
            if (known) ProviderUsageMonitor.Forget(provider);
            ProviderUsageMonitor? monitor = null;
            try { if (stored.Length > 0) monitor = new ProviderUsageMonitor(provider, ProviderUsageClient.Create(provider, TokenProtector.Unprotect(stored))); }
            catch (ProviderUsageException) { /* stored by another user or PC; the tab says so */ }
            _usageMonitors[provider] = (stored, monitor);
        }
    }

    private void StopUsage()
    {
        foreach (var provider in _usageMonitors.Values) provider.Monitor?.Dispose();
    }

    /// <summary>Only runs while a view that shows the figures is visible; logs and providers keep everything in between.</summary>
    private void RefreshUsageSources(bool force = false)
    {
        var now = DateTimeOffset.Now;
        if (_config.CloudTokensEnabled && (now - _cloudTokensAt >= CloudTokenInterval || now.Date != _cloudTokensAt.Date)) ReadCloudTokens();
        foreach (var provider in _usageMonitors.Values)
            if (provider.Monitor is { } monitor) _ = monitor.RefreshAsync(now, force);
        if (_config.ConvertApiCosts && _usageMonitors.Values.Any(m => m.Monitor is not null)) _ = _rates.RefreshAsync(now);
    }

    private async void ReadCloudTokens()
    {
        if (_cloudTokensReading) return;
        _cloudTokensReading = true;
        try
        {
            var reader = _cloudReader ??= CloudTokenReader.ForCurrentUser();
            _cloudTokens = await System.Threading.Tasks.Task.Run(() => reader.Scan(DateTimeOffset.Now));
        }
        catch { /* logs of other programs must never break the dashboard; the last values stay */ }
        finally
        {
            _cloudTokensAt = DateTimeOffset.Now;
            _cloudTokensReading = false;
        }
    }

    private static string LogProgram(UsageProvider provider) => provider == UsageProvider.Anthropic ? "Claude Code" : "Codex";

    private IReadOnlyList<UsageRow>? LogRows(UsageProvider provider)
        => !_config.CloudTokensEnabled ? null : provider == UsageProvider.Anthropic ? _cloudTokens?.ClaudeCode : _cloudTokens?.Codex;

    private bool HasKey(UsageProvider provider) => _usageMonitors.TryGetValue(provider, out var entry) && entry.Key.Length > 0;

    /// <summary>The provider's figures contain the program of the logs, so its logs must not be added.</summary>
    private bool LogsAreInApi(UsageProvider provider)
        => HasKey(provider) && (provider == UsageProvider.Anthropic ? _config.ClaudeCodeUsesApiKey : _config.CodexUsesApiKey);

    private static DateOnly Today(bool utc) => DateOnly.FromDateTime(utc ? DateTime.UtcNow : DateTime.Now);

    // ---- overview ---------------------------------------------------------------------

    private void RenderTokens()
    {
        var local = _localTokens.Day(DateTimeOffset.Now);
        KpiTokensLocal.Label = $"{Strings.Get("Tokens today")} · {Strings.Get("Local")}";
        KpiTokensLocal.Value = Fmt.Count(local?.Total);
        KpiTokensLocal.Detail = (local is { } tokens ? InAndOut(tokens) : Strings.Get("the model activity cannot be observed"))
            + Environment.NewLine + $"{Strings.Get("electricity (GPU only)")} {KpiCostToday.Value}";
        KpiTokensLocal.ToolTip = Strings.Get("tokens.local.tooltip");
        RenderProviderTile(KpiTokensAnthropic, UsageProvider.Anthropic, "Anthropic", "tokens.anthropic.tooltip");
        RenderProviderTile(KpiTokensOpenAi, UsageProvider.OpenAi, "OpenAI", "tokens.openai.tooltip");
    }

    private void RenderProviderTile(Controls.KpiTile tile, UsageProvider provider, string name, string tooltip)
    {
        tile.Visibility = _config.CloudTokensEnabled || HasKey(provider) ? Visibility.Visible : Visibility.Collapsed;
        if (tile.Visibility != Visibility.Visible) return;
        var lines = new List<string>();
        TokenUsage? total = null;
        if (HasKey(provider))
        {
            var monitor = _usageMonitors[provider].Monitor;
            if (monitor?.Latest is { } usage)
            {
                var rows = UsageTable.Within(usage.Rows, Today(utc: true), Today(utc: true)).ToList();
                var tokens = UsageTable.Sum(rows);
                var costs = UsageTable.Costs(rows);
                total = tokens;
                lines.Add($"API {Fmt.Count(tokens.Total)}" + (costs.Count > 0 ? " · " + Amounts(costs) + (Converted(costs) is { } own ? $" ≈ {own}" : "") : "") + FromCache(tokens));
            }
            else lines.Add("API: " + ProviderProblem(provider));
        }
        if (_config.CloudTokensEnabled && !LogsAreInApi(provider))
        {
            if (LogRows(provider) is { } logs)
            {
                var tokens = UsageTable.Sum(UsageTable.Within(logs, Today(utc: false), Today(utc: false)));
                lines.Add($"{LogProgram(provider)} " + (total is null ? $"· {InAndOut(tokens)}" : Fmt.Count(tokens.Total)) + FromCache(tokens));
                total = (total ?? default) + tokens;
            }
            else lines.Add($"{LogProgram(provider)}: {LogProblem()}");
        }
        tile.Label = $"{Strings.Get("Tokens today")} · {name}";
        tile.Value = Fmt.Count(total?.Total);
        tile.Detail = string.Join(Environment.NewLine, lines);
        tile.ToolTip = Strings.Get(tooltip);
    }

    private static string InAndOut(TokenUsage u) => $"{Strings.Get("input")} {Fmt.Count(u.Input)} · {Strings.Get("output")} {Fmt.Count(u.Output)}";

    private static string FromCache(TokenUsage u) => u.CacheRead > 0 ? $" · {Strings.Get("plus from cache")} {Fmt.Count(u.CacheRead)}" : "";

    private string LogProblem() => Strings.Get(_cloudTokens is null ? "reading the logs..." : "no logs on this computer");

    private string ProviderProblem(UsageProvider provider)
    {
        var monitor = _usageMonitors[provider].Monitor;
        return monitor is null ? Strings.Get("the stored admin key cannot be read, please enter it again")
            : monitor.Error is string error ? Strings.Message(error) : Strings.Get("reading the usage...");
    }

    /// <summary>Costs per currency. Small amounts keep four decimals, otherwise a cheap request would look free.</summary>
    private static string Amounts(IReadOnlyDictionary<string, double> costs)
        => string.Join(" + ", costs.OrderBy(c => c.Key, StringComparer.Ordinal)
            .Select(c => $"{Format.Number(c.Value, c.Value is > 0 and < 0.01 ? "0.0000" : "0.00")} {c.Key}"));

    /// <summary>The costs in the currency of the electricity price; null when that is off, not possible or not needed.</summary>
    private string? Converted(IReadOnlyDictionary<string, double> costs)
    {
        if (!_config.ConvertApiCosts || _rates.Latest is not { } rates || costs.Count == 0 || costs.Keys.All(c => c == _config.Currency)) return null;
        var sum = 0.0;
        foreach (var (currency, amount) in costs)
        {
            if (rates.Rate(currency, _config.Currency) is not { } rate) return null;
            sum += amount / rate;
        }
        return Amounts(new Dictionary<string, double> { [_config.Currency] = sum });
    }

    // ---- credit -----------------------------------------------------------------------

    private UsageProvider ShownProvider => _usageTab == UsageTab.Anthropic ? UsageProvider.Anthropic : UsageProvider.OpenAi;

    private void SetBalance_Click(object sender, RoutedEventArgs e)
    {
        var text = BalanceBox.Text.Trim();
        ApiBalance? balance = null;
        if (text.Length > 0)
        {
            if (!PriceText.TryParse(text, out var amount) || amount < 0) { BalanceText.Text = Strings.Get("Enter the credit as a number, for example 25.50"); return; }
            balance = ApiBalance.Set(amount, DateTimeOffset.Now, _usageMonitors[ShownProvider].Monitor?.Latest?.Rows ?? Array.Empty<UsageRow>());
        }
        if (ShownProvider == UsageProvider.Anthropic) _config.AnthropicBalance = balance;
        else _config.OpenAiBalance = balance;
        BalanceBox.Clear();
        try { LLM_Pilot.Core.Config.ConfigStore.Save(_config, LLM_Pilot.Core.Config.ConfigStore.DefaultPath); }
        catch { /* stays until the next save */ }
        RenderUsage();
    }

    private void BillingPage_Click(object sender, RoutedEventArgs e)
    {
        var page = ShownProvider == UsageProvider.Anthropic ? "https://platform.claude.com/spending/billing" : "https://platform.openai.com/settings/organization/billing/overview";
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page) { UseShellExecute = true })?.Dispose(); }
        catch { /* no browser */ }
    }

    private void RenderBalance(UsageProvider provider, ProviderUsage? usage)
    {
        BalancePanel.Visibility = HasKey(provider) ? Visibility.Visible : Visibility.Collapsed;
        if ((provider == UsageProvider.Anthropic ? _config.AnthropicBalance : _config.OpenAiBalance) is not { } balance)
        {
            BalanceText.Text = Strings.Get("Remaining credit: not entered yet");
            return;
        }
        var left = new Dictionary<string, double> { [ApiBalance.Currency] = balance.Remaining(usage?.Rows ?? Array.Empty<UsageRow>()) };
        BalanceText.Text = $"{Strings.Get("Remaining credit (estimated)")}: {Amounts(left)}" + (Converted(left) is { } own ? $" ≈ {own}" : "")
            + $" · {Strings.Get("entered")} {Time(balance.SetAt)}: {Amounts(new Dictionary<string, double> { [ApiBalance.Currency] = balance.Amount })}";
    }

    /// <summary>Limits and credits of the plan behind Codex, one line; empty when its logs do not contain them.</summary>
    private string CodexPlan()
    {
        if (_cloudTokens?.Limits is not { } plan) return "";
        var parts = plan.Limits.Select(limit =>
        {
            var hours = limit.Window.TotalHours;
            var name = hours <= 0 ? Strings.Get("limit") : hours < 24 ? $"{Format.Number(hours, "0.#")} {Strings.Get("hours")}" : $"{Format.Number(hours / 24, "0.#")} {Strings.Get("days")}";
            return limit.ResetsAt <= DateTimeOffset.Now ? $"{name}: {Strings.Get("reset since then")}"
                : $"{name}: {Format.Number(Math.Max(0, 100 - limit.UsedPercent), "0")} % {Strings.Get("left")}" + (limit.ResetsAt is { } at ? $" ({Strings.Get("renewed")} {Time(at)})" : "");
        }).ToList();
        if (plan.Credits is { Length: > 0 } credits)
            parts.Add($"{Strings.Get("Credits")}: " + (double.TryParse(credits, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number) ? Format.Number(number, "0.##") : credits));
        return Environment.NewLine + $"{Strings.Get("ChatGPT plan at")} {Time(plan.At)} · " + string.Join(" · ", parts);
    }

    // ---- tabs -------------------------------------------------------------------------

    private void UsageTab_Click(object sender, RoutedEventArgs e)
    {
        _usageTab = Enum.Parse<UsageTab>((string)((FrameworkElement)sender).Tag);
        _openGroups.Clear();
        RenderUsage();
    }

    private void UsageRange_Click(object sender, RoutedEventArgs e)
    {
        var range = Enum.Parse<UsageRange>((string)((FrameworkElement)sender).Tag);
        if (range == _usageRange) return;
        // "All" starts with one line per month; months say nothing within the other ranges.
        if (range == UsageRange.All) (_groupingBeforeAll, _usageGrouping) = (_usageGrouping, UsageGrouping.Month);
        else if (_usageRange == UsageRange.All)
            _usageGrouping = _usageGrouping != UsageGrouping.Month ? _usageGrouping : _groupingBeforeAll ?? UsageGrouping.Program;
        _usageRange = range;
        _openGroups.Clear();
        RenderUsage();
    }

    private void UsageGrouping_Click(object sender, RoutedEventArgs e)
    {
        _usageGrouping = Enum.Parse<UsageGrouping>((string)((FrameworkElement)sender).Tag);
        if (_usageGrouping == UsageGrouping.Day && _usageRange == UsageRange.All) _usageGrouping = UsageGrouping.Month;
        _openGroups.Clear();
        RenderUsage();
    }

    private void RenderUsage()
    {
        MarkActiveTab(UsageEnergyButton, _usageTab == UsageTab.Energy);
        MarkActiveTab(UsageLocalButton, _usageTab == UsageTab.Local);
        MarkActiveTab(UsageAnthropicButton, _usageTab == UsageTab.Anthropic);
        MarkActiveTab(UsageOpenAiButton, _usageTab == UsageTab.OpenAi);
        EnergyPanel.Visibility = _usageTab == UsageTab.Energy ? Visibility.Visible : Visibility.Collapsed;
        UsagePanel.Visibility = _usageTab == UsageTab.Energy ? Visibility.Collapsed : Visibility.Visible;
        if (_usageTab == UsageTab.Energy) return;

        MarkActiveTab(UsageTodayButton, _usageRange == UsageRange.Today);
        MarkActiveTab(UsageWeekButton, _usageRange == UsageRange.Week);
        MarkActiveTab(UsageMonthButton, _usageRange == UsageRange.Month);
        MarkActiveTab(UsageLastMonthButton, _usageRange == UsageRange.LastMonth);
        MarkActiveTab(UsageAllButton, _usageRange == UsageRange.All);
        MarkActiveTab(UsageByProgramButton, _usageGrouping == UsageGrouping.Program);
        MarkActiveTab(UsageByModelButton, _usageGrouping == UsageGrouping.Model);
        MarkActiveTab(UsageByDayButton, _usageGrouping is UsageGrouping.Day or UsageGrouping.Month);
        UsageByDayButton.Content = Strings.Get(_usageRange == UsageRange.All ? "Month" : "Day");
        UsageByProgramButton.Content = Strings.Get(_usageTab == UsageTab.Local ? "Backend" : "Program");
        LogUsageSection.Visibility = _usageTab == UsageTab.Local || !_config.CloudTokensEnabled ? Visibility.Collapsed : Visibility.Visible;
        BalancePanel.Visibility = Visibility.Collapsed;
        if (_usageTab == UsageTab.Local) RenderLocalUsage();
        else RenderProviderUsage(_usageTab == UsageTab.Anthropic ? UsageProvider.Anthropic : UsageProvider.OpenAi);
    }

    private void RenderLocalUsage()
    {
        UsageTitle.Text = Strings.Get("Local models");
        var rows = _localTokens.Rows();
        UsageStatusText.Text = Strings.Get("usage.local.note") + Environment.NewLine + $"{Strings.Get("electricity (GPU only)")}: {LocalCost()}" + Since(rows);
        Show(UsageGrid, InRange(rows, utc: false), "Backend", "not split up", "not split up", showCost: false);
    }

    /// <summary>Since when the view of all months has figures; empty in the other ranges.</summary>
    private string Since(IReadOnlyList<UsageRow>? rows)
        => _usageRange == UsageRange.All && rows is { Count: > 0 } ? " · " + Since(rows.Min(r => r.Day)) : "";

    private static string Since(DateOnly day) => $"{Strings.Get("recorded since")} {day.ToString("d", Format.Culture)}";

    /// <summary>Electricity of the same days as the table. It is measured for the whole GPU and not per model.</summary>
    private string LocalCost()
    {
        if (_energyHistory is null) return _usageRange == UsageRange.Today ? _energy!.FormatCost(_energy.TodayWh) : Format.Na;
        string Key(DateOnly day) => EnergyHistoryStore.KeyFor(EnergyPeriod.Day, new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0))));
        var (first, last) = (Key(UsageTable.First(_usageRange, Today(utc: false))), Key(UsageTable.Last(_usageRange, Today(utc: false))));
        var days = _energyHistory.Document.Entries.Where(e => e.Period == EnergyPeriod.Day
            && string.CompareOrdinal(e.Key, first) >= 0 && string.CompareOrdinal(e.Key, last) <= 0).ToList();
        return days.Count == 0 ? Format.Na : Money(days.SelectMany(d => d.CostByCurrency).GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.Sum(c => c.Value)));
    }

    private void RenderProviderUsage(UsageProvider provider)
    {
        UsageTitle.Text = Strings.Get("Billed through the API");
        var usage = HasKey(provider) ? _usageMonitors[provider].Monitor?.Latest : null;
        var status = new List<string>();
        if (!HasKey(provider)) status.Add(Strings.Get("usage.nokey"));
        else
        {
            if (usage is null || _usageMonitors[provider].Monitor?.Error is not null) status.Add(ProviderProblem(provider));
            if (usage is not null)
                status.Add($"{Strings.Get("read at")} {Time(usage.FetchedAt)}"
                    + (usage.DataUntil is { } until ? $" · {Strings.Get("figures of the provider up to")} {Time(until)}" : "") + $" · {Strings.Get("days in UTC")}");
            if (usage?.Rows.Any(r => r.Program.StartsWith(UsageTable.ProjectPrefix, StringComparison.Ordinal)) == true) status.Add(Strings.Get("usage.perproject"));
            if (_usageRange == UsageRange.All && usage?.Since is { } since)
                status.Add(Since(since) + (_usageMonitors[provider].Monitor!.HistoryComplete(DateTimeOffset.Now) ? "" : $" · {Strings.Get("older months are still missing")}"));
        }
        if (usage is not null && Converted(UsageTable.Costs(usage.Rows)) is not null && _rates.Latest is { } rates && rates.Rate("USD", _config.Currency) is { } rate)
            status.Add($"1 {_config.Currency} = {Format.Number(rate, "0.0000")} USD ({Strings.Get("rate of the ECB of")} {rates.Day.ToString("d", Format.Culture)}) · {Strings.Get("costs without tax")}");
        UsageStatusText.Text = string.Join(Environment.NewLine, status);
        RenderBalance(provider, usage);
        Show(UsageGrid, usage is null ? null : InRange(usage.Rows, utc: true), "Program (API key)", "without an API key", "other", showCost: true);

        if (!_config.CloudTokensEnabled) return;
        var logs = LogRows(provider);
        LogUsageTitle.Text = $"{LogProgram(provider)} · {Strings.Get("from the logs on this computer")}";
        LogUsageText.Text = logs is null ? LogProblem() : Strings.Get(LogsAreInApi(provider) ? "usage.logs.api" : "usage.logs.plan") + Since(logs) + (provider == UsageProvider.OpenAi ? CodexPlan() : "");
        Show(LogUsageGrid, logs is null ? null : InRange(logs, utc: false), "Project folder", "unknown folder", "unknown model", showCost: false);
    }

    private static string Time(DateTimeOffset time)
        => time.LocalDateTime.Date == DateTime.Today ? time.LocalDateTime.ToString("t", Format.Culture) : time.LocalDateTime.ToString("g", Format.Culture);

    private List<UsageRow> InRange(IEnumerable<UsageRow> rows, bool utc)
        => UsageTable.Within(rows, UsageTable.First(_usageRange, Today(utc)), UsageTable.Last(_usageRange, Today(utc))).ToList();

    private void Show(DataGrid grid, List<UsageRow>? rows, string programHeader, string noProgram, string noModel, bool showCost)
    {
        grid.Visibility = rows is null ? Visibility.Collapsed : Visibility.Visible;
        if (rows is null) return;
        grid.Columns[0].Header = Strings.Get(_usageGrouping switch { UsageGrouping.Program => programHeader, UsageGrouping.Model => "Model", UsageGrouping.Month => "Month", _ => "Day" });
        grid.Columns[3].Visibility = _usageTab == UsageTab.Local ? Visibility.Collapsed : Visibility.Visible;
        grid.Columns[4].Visibility = showCost ? Visibility.Visible : Visibility.Collapsed;
        grid.Columns[5].Visibility = showCost && Converted(UsageTable.Costs(rows)) is not null ? Visibility.Visible : Visibility.Collapsed;
        grid.Columns[5].Header = $"{Strings.Get("Costs")} ({_config.Currency})";

        var shown = new List<UsageTableRow>();
        foreach (var line in UsageTable.Build(rows, _usageGrouping))
        {
            var group = line.Parent ?? line.Name;
            var open = _openGroups.Contains((grid, group));
            if (line.Parent is not null && !open) continue;
            var isModel = line.Parent is null ? _usageGrouping == UsageGrouping.Model : _usageGrouping == UsageGrouping.Program;
            var name = line.Parent is null && _usageGrouping == UsageGrouping.Day
                ? DateOnly.ParseExact(line.Name, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("d", Format.Culture)
                : line.Parent is null && _usageGrouping == UsageGrouping.Month
                ? DateOnly.ParseExact(line.Name + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("MMMM yyyy", Format.Culture)
                : !isModel && line.Name.StartsWith(UsageTable.ProjectPrefix, StringComparison.Ordinal)
                ? $"{line.Name[UsageTable.ProjectPrefix.Length..]} · {Strings.Get("costs of all keys")}"
                : line.Name.Length > 0 ? line.Name : Strings.Get(isModel ? noModel : noProgram);
            shown.Add(Row(group, line.Parent is not null, false, (line.Parent is not null ? "      " : open ? "▾ " : "▸ ") + name, line.Tokens, line.Costs));
        }
        shown.Add(Row("", false, true, Strings.Get("Total"), UsageTable.Sum(rows), UsageTable.Costs(rows)));
        if (grid.ItemsSource is IEnumerable<UsageTableRow> current && current.SequenceEqual(shown)) return;
        var selected = grid.SelectedIndex;
        grid.ItemsSource = shown;
        if (selected < shown.Count) grid.SelectedIndex = selected;
    }

    private UsageTableRow Row(string group, bool isDetail, bool isTotal, string name, TokenUsage tokens, IReadOnlyDictionary<string, double> costs)
        => new(group, isDetail, isTotal, name, Fmt.Count(tokens.Input), Fmt.Count(tokens.Output), Fmt.Count(tokens.CacheRead), costs.Count == 0 ? "–" : Amounts(costs), Converted(costs) ?? "–");

    /// <summary>A click on a group opens or closes its details.</summary>
    private void UsageGrid_Click(object sender, MouseButtonEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is Visual and not DataGridRow) element = VisualTreeHelper.GetParent(element);
        if (element is DataGridRow { Item: UsageTableRow row }) ToggleGroup((DataGrid)sender, row);
    }

    private void UsageGrid_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space) || sender is not DataGrid { SelectedItem: UsageTableRow row } grid) return;
        e.Handled = true;
        ToggleGroup(grid, row);
    }

    private void ToggleGroup(DataGrid grid, UsageTableRow row)
    {
        if (row.IsDetail || row.IsTotal) return;
        if (!_openGroups.Remove((grid, row.Group))) _openGroups.Add((grid, row.Group));
        RenderUsage();
    }
}
