using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AppTheme = LLM_Pilot.Core.Models.ThemeMode;

namespace LLM_Pilot;

/// <summary>Applies the configured theme to a window: its resources and the title bar that Windows draws.</summary>
internal static class WindowTheme
{
    private const int DwmUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Apply(Window window, AppTheme mode)
    {
        var light = (mode == AppTheme.System ? SystemTheme() : mode) == AppTheme.Light;
        try
        {
            var theme = new ResourceDictionary { Source = new Uri(light ? "/Themes/Light.xaml" : "/Themes/Dark.xaml", UriKind.Relative) };
            window.Resources.MergedDictionaries.Clear();
            window.Resources.MergedDictionaries.Add(theme);
        }
        catch
        {
            // A missing theme resource must not take the window down; keep the default.
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) { SetTitleBar(window, light); return; }
        void OnSourceInitialized(object? sender, EventArgs e)
        {
            window.SourceInitialized -= OnSourceInitialized;
            SetTitleBar(window, light);
        }
        window.SourceInitialized += OnSourceInitialized;
    }

    private static void SetTitleBar(Window window, bool light)
    {
        var dark = light ? 0 : 1;
        // Older Windows versions do not know the attribute and return an error; the title bar then stays light.
        try { _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int)); }
        catch (DllNotFoundException) { }
    }

    private static AppTheme SystemTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 1 ? AppTheme.Light : AppTheme.Dark;
        }
        catch { return AppTheme.Dark; }
    }
}
