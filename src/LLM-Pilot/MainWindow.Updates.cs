using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Updates;

namespace LLM_Pilot;

/// <summary>Tells the user about a new version. Downloading and installing stay with the user.</summary>
public partial class MainWindow
{
    private static readonly Version? InstalledVersion = typeof(MainWindow).Assembly.GetName().Version;
    /// <summary>The first check waits until the start is over.</summary>
    private DateTimeOffset _nextUpdateCheck = DateTimeOffset.Now.AddSeconds(10);
    private Version? _newVersion;
    private bool _updateHidden;

    /// <summary>Raised with the finished text, once per new version; the application shows it at the tray icon.</summary>
    public event Action<string>? UpdateFound;

    private async void CheckForUpdate()
    {
        var now = DateTimeOffset.Now;
        if (!_config.UpdateCheckEnabled || now < _nextUpdateCheck) return;
        _nextUpdateCheck = now + UpdateCheck.RetryInterval;
        var latest = await Task.Run(() => UpdateCheck.GetLatestAsync());
        if (latest is null) return;
        _nextUpdateCheck = now + UpdateCheck.Interval;
        if (!UpdateCheck.IsNewer(latest, InstalledVersion)) return;

        if (latest != _newVersion) _updateHidden = false;
        _newVersion = latest;
        RenderUpdate();
        if (_config.UpdateNotified == latest.ToString()) return;
        _config.UpdateNotified = latest.ToString();
        try { ConfigStore.Save(_config, ConfigStore.DefaultPath); }
        catch { /* the notification may then come once more after a restart */ }
        UpdateFound?.Invoke(UpdateText(latest));
    }

    private static string UpdateText(Version version)
        => Strings.Get("LLM-PILOT {0} is available. Version {1} is installed.", version, InstalledVersion?.ToString(3) ?? "?");

    private void RenderUpdate()
    {
        var version = _config.UpdateCheckEnabled && !_updateHidden ? _newVersion : null;
        UpdateBar.Visibility = version is null ? Visibility.Collapsed : Visibility.Visible;
        if (version is not null) UpdateBarText.Text = UpdateText(version);
    }

    private void UpdateOpen_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(UpdateCheck.DownloadPage) { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { FooterText.Text = UpdateCheck.DownloadPage; } // no browser: the address can at least be read
    }

    private void UpdateHide_Click(object sender, RoutedEventArgs e)
    {
        _updateHidden = true;
        RenderUpdate();
    }
}
