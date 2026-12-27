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
        menu.Items.Add(Item("Open dashboard", open));
        menu.Items.Add(Item("Show status", showCompact));
        if (settings is not null) menu.Items.Add(Item("Settings", settings));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("Exit", exit));
        // Translated on every opening, so that a changed language needs no restart.
        menu.Opening += (_, _) =>
        {
            foreach (ToolStripItem item in menu.Items)
                if (item.Tag is string key) item.Text = Strings.Get(key);
        };

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = title,
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
        _icon.BalloonTipClicked += (_, _) => open();
        // Left click shows the compact status window, double click opens the dashboard (F01).
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) showCompact();
        };
    }

    private static ToolStripMenuItem Item(string key, Action action)
        => new(Strings.Get(key), null, (_, _) => action()) { Tag = key };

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
