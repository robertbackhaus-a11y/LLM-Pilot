using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace LLM_Pilot.Tests;

/// <summary>
/// ST03 regression guard for the v0.9.2 defect "the setup starts LLM-PILOT several times in a row".
/// The Inno Setup script is parsed as text (no Inno Setup dependency in the test run) and the
/// [Run] section is checked: exactly one launch entry, gated by the "launch_now" task and
/// skipped in silent installations. A second entry, or an ungated one, reintroduces the bug.
/// </summary>
public class InstallerScriptTests
{
    private static readonly string ScriptPath =
        Path.Combine(FindRepoRoot(), "installer", "LLM-Pilot.iss");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LLM-Pilot.sln")))
            dir = dir.Parent;
        if (dir is null) throw new InvalidOperationException("Repository root (LLM-Pilot.sln) not found from " + AppContext.BaseDirectory);
        return dir.FullName;
    }

    private static string Script()
    {
        Assert.True(File.Exists(ScriptPath), "installer\\LLM-Pilot.iss must exist at " + ScriptPath);
        return File.ReadAllText(ScriptPath);
    }

    /// <summary>Returns the non-empty, non-comment lines of the named section, up to the next header.</summary>
    private static List<string> Section(string text, string name)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var result = new List<string>();
        var inSection = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("[", StringComparison.Ordinal))
            {
                inSection = line.StartsWith("[" + name, StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inSection) continue;
            if (line.Length == 0) continue;
            if (line.StartsWith(";", StringComparison.Ordinal)) continue;
            result.Add(line);
        }
        return result;
    }

    private static string? Option(string line, string key)
    {
        var m = Regex.Match(line, @"(^|[;\s])" + Regex.Escape(key) + @"\s*:\s*(.*)$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var value = m.Groups[2].Value.Trim();
        int semicolon = value.IndexOf(';');
        if (semicolon >= 0) value = value.Substring(0, semicolon).Trim();
        if (value.Length >= 2 && value.StartsWith("\"") && value.EndsWith("\""))
            value = value.Substring(1, value.Length - 2);
        return value.Length == 0 ? null : value;
    }

    [Fact]
    public void Run_section_has_exactly_one_launch_entry()
    {
        var entries = Section(Script(), "Run");
        Assert.NotEmpty(entries);
        Assert.Single(entries);
    }

    [Fact]
    public void The_single_run_entry_launches_the_installed_application()
    {
        var entry = Assert.Single(Section(Script(), "Run"));
        Assert.Equal("{app}\\{#MyAppExeName}", Option(entry, "Filename"));
        Assert.Equal("--minimized", Option(entry, "Parameters"));
    }

    [Fact]
    public void The_single_run_entry_is_gated_by_the_launch_now_task_and_skipped_when_silent()
    {
        var entry = Assert.Single(Section(Script(), "Run"));
        var flags = (Option(entry, "Flags") ?? string.Empty)
            .Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("postinstall", flags, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("skipifsilent", flags, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("nowait", flags, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("launch_now", (Option(entry, "Tasks") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Launch_now_task_exists_and_is_offered_for_the_main_component()
    {
        var tasks = Section(Script(), "Tasks");
        var launchNow = tasks.Where(t => Option(t, "Name")?.Equals("launch_now", StringComparison.OrdinalIgnoreCase) == true).ToList();
        Assert.Single(launchNow);
        Assert.Contains("main", Option(launchNow[0], "Components")?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void No_other_section_launches_the_application()
    {
        // Only the [Run] section may start the app; a stray launch elsewhere (e.g. in [Files] via
        // postinstall flag or a second [Run] header) would resurrect the duplicated-start bug.
        var text = Script();
        var runHeaders = Regex.Matches(text, @"(?im)^\s*\[\s*Run\s*\]");
        Assert.Single(runHeaders);
        var launches = Regex.Matches(text, @"(?im)^\s*Filename\s*:\s*""\{app\}\\\{#MyAppExeName\}""")
            .Count(m => !Section(text, "Run").Any(l => l.StartsWith(m.Value.Trim(), StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(0, launches);
    }

    [Fact]
    public void An_update_leaves_the_autostart_entry_alone()
    {
        var text = Script();
        var task = Assert.Single(Section(text, "Tasks"), t => Option(t, "Name") == "autostart");
        Assert.Equal("IsFirstInstall", Option(task, "Check"));
        var install = text[text.IndexOf("procedure CurStepChanged", StringComparison.Ordinal)..text.IndexOf("procedure CurUninstallStepChanged", StringComparison.Ordinal)];
        Assert.Contains("if WizardIsTaskSelected('autostart') then", install);
        Assert.Contains("RegWriteStringValue(HKCU, RunKey, 'LLM-PILOT'", install);
        Assert.DoesNotContain("RegDeleteValue", install);
        Assert.Contains("RegDeleteValue(HKCU, 'Software\\Microsoft\\Windows\\CurrentVersion\\Run', 'LLM-PILOT')", text); // uninstall
    }
}
