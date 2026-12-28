using System;
using System.Collections.Generic;
using System.Linq;
using LLM_Pilot.Core.Alerts;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Diagnostics;
using LLM_Pilot.Core.Metrics;

namespace LLM_Pilot;

/// <summary>Windows notifications for conditions that need attention while the dashboard is hidden.</summary>
public partial class MainWindow
{
    /// <summary>The month's costs change slowly, and adding them up reads the whole energy history.</summary>
    private static readonly TimeSpan BudgetCheckInterval = TimeSpan.FromMinutes(1);
    private readonly AlertMonitor _alerts = new();
    private readonly OutageDetector _outage = new();
    private DateTimeOffset _budgetCheckedAt;

    /// <summary>Raised with the finished text; the application shows it at the tray icon.</summary>
    public event Action<string>? AlertRaised;

    private void CheckAlerts(IReadOnlyList<DiagnosticFinding> findings)
    {
        var now = DateTimeOffset.Now;
        var texts = new List<string>();
        void Check(AlertKind kind, bool enabled, bool active, Func<string> text)
        {
            if (enabled && _alerts.ShouldNotify(kind, active, now)) texts.Add(text());
        }

        DiagnosticFinding? Confirmed(string rule) => findings.FirstOrDefault(f => f.RuleId == rule && f.IsConfirmed);
        var hot = Confirmed("DG02.thermal");
        Check(AlertKind.Temperature, _config.AlertTemperature, hot is not null || Confirmed("DG02.throttle.thermal") is not null, () => hot is null
            ? Strings.Get("alert.throttled")
            : string.Format(Strings.Get("alert.temperature"), Fmt.Temp(hot.Values["mean"]), _config.DiagnosticWindowMinutes, Fmt.Temp(hot.Values["threshold"])));

        var full = Confirmed("DG02.vram");
        Check(AlertKind.Vram, _config.AlertVram, full is not null, () =>
            string.Format(Strings.Get("alert.vram"), Fmt.Pct(full!.Values["mean"]), _config.DiagnosticWindowMinutes));

        var status = _ollama.Latest;
        Check(AlertKind.Outage, _config.AlertOutage, _outage.IsOut(status.State, status.Timestamp), () =>
            string.Format(BackendText("alert.outage"), _config.OllamaEndpoint));

        CheckBudget(now, texts);
        if (texts.Count > 0) AlertRaised?.Invoke(string.Join(Environment.NewLine, texts));
    }

    private void CheckBudget(DateTimeOffset now, List<string> texts)
    {
        if (!_config.AlertBudget || _config.MonthlyBudget <= 0 || now - _budgetCheckedAt < BudgetCheckInterval) return;
        _budgetCheckedAt = now;
        var cost = CurrentMonth(now).CostSoFar;
        if (BudgetAlert.Due(_config.BudgetAlertShown, cost, _config.MonthlyBudget, now, out var key) is not int percent) return;
        _config.BudgetAlertShown = key;
        try { ConfigStore.Save(_config, ConfigStore.DefaultPath); }
        catch { /* the notification may then come once more after a restart */ }
        texts.Add(string.Format(Strings.Get(percent >= 100 ? "alert.budget.reached" : "alert.budget.near"), Money(cost), Money(_config.MonthlyBudget)));
    }

    /// <summary>Costs of the running month: the whole PC when a meter supplies it, otherwise the GPU.</summary>
    private MonthForecast CurrentMonth(DateTimeOffset now)
    {
        var forecast = MonthForecast.Compute(_energyHistory?.Document, now, _config.Currency, wholePc: true);
        return forecast.CostSoFar is null ? MonthForecast.Compute(_energyHistory?.Document, now, _config.Currency, wholePc: false) : forecast;
    }
}
