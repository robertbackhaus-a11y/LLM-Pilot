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
internal static class AutoStart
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

    /// <summary>Points an existing entry at the running executable when it moved.</summary>
    public static string? Repair()
    {
        var target = RegisteredPath();
        if (string.IsNullOrEmpty(target)) return null;
        var exe = CurrentExe();
        if (string.Equals(target.Trim('"'), exe, StringComparison.OrdinalIgnoreCase)) return null;
        Set(true);
        return "Autostart now points at " + exe;
    }

    internal static string CurrentExe() =>
        Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unknown");
}
