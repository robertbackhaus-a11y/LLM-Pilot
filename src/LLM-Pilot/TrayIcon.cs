using System;
using System.Drawing;
using System.Windows.Forms;
using WinForms = System.Windows.Forms;

namespace LLM_Pilot;

/// <summary>
/// System-tray icon adapted from LuefterPilot.TrayIcon: dynamic icon, left click shows the compact
/// window, double click opens the dashboard, right click opens the context menu with "Exit".
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;

    public TrayIcon(Action open, Action showCompact, Action exit, string title = "LLM-PILOT", Action? settings = null)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open dashboard", null, (_, _) => open());
        menu.Items.Add("Show status", null, (_, _) => showCompact());
        if (settings is not null) menu.Items.Add("Settings…", null, (_, _) => settings());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = title,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
        // Left click shows the compact status window, double click opens the dashboard (F01).
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) showCompact();
        };
    }

    /// <summary>Application icon from the WPF resources, scaled to the tray size.</summary>
    private static Icon LoadIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/LLM-Pilot.ico"));
            if (res is not null)
                using (res.Stream)
                    return new Icon(res.Stream, SystemInformation.SmallIconSize);
        }
        catch { /* fall back below */ }
        return SystemIcons.Application;
    }

    public void SetText(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    public void ShowInfo(string text) =>
        _icon.ShowBalloonTip(5000, "LLM-PILOT", text, ToolTipIcon.Info);

    public void ShowWarning(string text) =>
        _icon.ShowBalloonTip(5000, "LLM-PILOT", text, ToolTipIcon.Warning);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
