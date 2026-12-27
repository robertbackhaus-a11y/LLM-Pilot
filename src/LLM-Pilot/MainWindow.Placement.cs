using System;
using System.Windows;

namespace LLM_Pilot;

/// <summary>Remembers size and position of the main window between two starts.</summary>
public partial class MainWindow
{
    private void RestorePlacement()
    {
        if (_config.WindowWidth is not double width || _config.WindowHeight is not double height
            || _config.WindowLeft is not double left || _config.WindowTop is not double top) return;

        var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        Width = Math.Clamp(width, MinWidth, Math.Max(MinWidth, screens.Width));
        Height = Math.Clamp(height, MinHeight, Math.Max(MinHeight, screens.Height));
        if (IsReachable(left, top, Width, screens))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        if (_config.WindowMaximized) WindowState = WindowState.Maximized;
    }

    /// <summary>
    /// True when enough of the title bar lies on the screens to drag the window. A monitor may have been removed
    /// since the last start; the window is then centred instead of opening where nobody can see it.
    /// </summary>
    public static bool IsReachable(double left, double top, double width, Rect screens)
        => left + width >= screens.Left + 100 && left <= screens.Right - 100
           && top >= screens.Top - 10 && top <= screens.Bottom - 40;

    /// <summary>Copies the current placement into the configuration; a window that was never shown changes nothing.</summary>
    public void RememberPlacement()
    {
        var bounds = RestoreBounds; // size before maximizing or minimizing
        if (bounds.IsEmpty || !double.IsFinite(bounds.Left) || !double.IsFinite(bounds.Top)) return;
        _config.WindowLeft = bounds.Left;
        _config.WindowTop = bounds.Top;
        _config.WindowWidth = bounds.Width;
        _config.WindowHeight = bounds.Height;
        if (WindowState != WindowState.Minimized) _config.WindowMaximized = WindowState == WindowState.Maximized;
    }
}
