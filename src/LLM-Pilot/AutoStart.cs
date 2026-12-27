using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace LLM_Pilot;

/// <summary>
/// Windows autostart. Adapted from LuefterPilot.AutoStart, which uses a Task Scheduler logon task;
/// for LLM-PILOT (no elevation required) the simpler and more transparent HKCU Run entry is used,
/// because it needs no rights and the user can inspect it in the registry.
/// </summary>
public static class AutoStart
{
    private const string RunValueName = "LLM-Pilot";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string value && value.Length > 0;
        }
        catch (Exception) { return false; }
    }

    /// <summary>
    /// True when the HKCU Run key can be written on this machine. This is the condition for the
    /// settings dialog to offer the autostart option at all: <see cref="IsEnabled"/> is false on a
    /// first run (no entry yet), and using it to gate the checkbox would make autostart
    /// unreachable for every user who never had an entry.
    /// </summary>
    public static bool IsAvailable()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            return key is not null;
        }
        catch (Exception) { return false; }
    }

    /// <summary>Executable path the Run entry points at, or null when no entry exists.</summary>
    public static string? RegisteredPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) as string;
        }
        catch (Exception) { return null; }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (enabled)
            key?.SetValue(RunValueName, $"\"{CurrentExe()}\" --minimized");
        else if (key?.GetValue(RunValueName) is not null)
            key?.DeleteValue(RunValueName, throwOnMissingValue: false);
    }

    /// <summary>Path of the program in a command line such as <c>"C:\App\LLM-Pilot.exe" --minimized</c>.</summary>
    public static string ExecutableOf(string command)
    {
        var text = command.Trim();
        if (text.StartsWith('"'))
        {
            var end = text.IndexOf('"', 1);
            return end > 0 ? text[1..end] : text[1..];
        }
        var arguments = text.IndexOf(" --", StringComparison.Ordinal);
        return arguments > 0 ? text[..arguments] : text;
    }

    /// <summary>Points an existing entry at the running executable when it moved.</summary>
    public static string? Repair()
    {
        var target = RegisteredPath();
        if (string.IsNullOrEmpty(target)) return null;
        var exe = CurrentExe();
        if (string.Equals(ExecutableOf(target), exe, StringComparison.OrdinalIgnoreCase)) return null;
        Set(true);
        return Strings.Get("Autostart now points at {0}", exe);
    }

    internal static string CurrentExe() =>
        Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unknown");
}
