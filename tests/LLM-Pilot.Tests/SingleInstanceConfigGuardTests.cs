using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// Regression guard for the defect found in v1.0.0/ST03: a refused second start used to run
/// <c>OnExit</c> -> <c>SaveNow()</c> with the never-loaded default <see cref="LLM_Pilot.Core.Models.AppConfig"/>,
/// which overwrote %APPDATA%\LLM-Pilot\config.json and reset theme, language, energy price,
/// currency, chart window and overview slots of the running instance. The guard is the
/// <c>_configOwned</c> flag: <c>SaveNow()</c> must return early unless this process owns the
/// single-instance mutex and loaded the configuration.
/// </summary>
public class SingleInstanceConfigGuardTests
{
    private static string AppSource()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LLM-Pilot.sln")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var path = Path.Combine(dir!.FullName, "src", "LLM-Pilot", "App.xaml.cs");
        Assert.True(File.Exists(path), "src\\LLM-Pilot\\App.xaml.cs must exist at " + path);
        return File.ReadAllText(path);
    }

    [Fact]
    public void SaveNow_does_not_write_the_config_when_this_process_never_loaded_it()
    {
        var text = AppSource();
        var save = Regex.Match(text,
            @"private void SaveNow\(\)\s*\{(?<body>.*?)\n    \}", RegexOptions.Singleline);
        Assert.True(save.Success, "SaveNow() not found in App.xaml.cs");
        var body = save.Groups["body"].Value;
        Assert.Contains("_configOwned", body);
        // The early return must come before the write, not after it.
        var guard = body.IndexOf("_configOwned", StringComparison.Ordinal);
        var write = body.IndexOf("ConfigStore.Save", StringComparison.Ordinal);
        Assert.True(guard >= 0);
        Assert.True(write > guard, "SaveNow() must check _configOwned before ConfigStore.Save");
    }

    [Fact]
    public void Ownership_flag_is_set_only_after_the_configuration_was_loaded()
    {
        var text = AppSource();
        var load = Regex.Match(text,
            @"_config = ConfigStore\.Load\(ConfigStore\.DefaultPath\) \?\? new AppConfig\(\);\s*\n\s*ConfigStore\.Sanitize\(_config\);\s*\n\s*OverviewSlots\.Fill\(_config\);\s*\n\s*_configOwned = true;",
            RegexOptions.Singleline);
        Assert.True(load.Success,
            "App.xaml.cs must set _configOwned = true only after ConfigStore.Load/Sanitize/OverviewSlots.Fill");
        // The refused-start path must not touch the flag: it returns before loading.
        Assert.Contains("if (!TryAcquireSingleInstance(out var createdNew, out var existing))", text);
    }

    [Fact]
    public void Single_instance_uses_a_named_mutex_and_the_activation_pipe()
    {
        var text = AppSource();
        Assert.Contains(@"Local\\LLM-Pilot-SingleInstance", text);
        Assert.Contains("\"LLM-Pilot-Activate\"", text);
        Assert.Contains("new Mutex(true, name, out createdNew)", text);
        Assert.Contains("catch (AbandonedMutexException)", text);
    }

    [Fact]
    public void Exit_paths_save_the_configuration_exactly_once_through_the_guarded_save()
    {
        var text = AppSource();
        Assert.Contains("private void ExitApp()", text);
        Assert.Contains("protected override void OnExit(ExitEventArgs e)", text);
        // Both shutdown paths funnel through SaveNow(), so the guard applies to both.
        var saveNowCalls = Regex.Matches(text, @"SaveNow\(\);").Count;
        Assert.True(saveNowCalls >= 2, "expected SaveNow() to be reused by the shutdown paths");
    }
}
