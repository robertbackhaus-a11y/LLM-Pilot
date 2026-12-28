using System.Diagnostics;
using System.Management;
using System.Net;
using LLM_Pilot.Core.Network;

namespace LLM_Pilot.Core.Ollama;

/// <summary>Windows implementation: TCP listener table, process list, WMI parent lookup.</summary>
public sealed class WindowsOllamaServerHost : IOllamaServerHost
{
    public string? OllamaHostVariable => Environment.GetEnvironmentVariable("OLLAMA_HOST");

    public int? FindListener(IPAddress address, int port) => TcpTableNative.FindListener(address, port);

    public OllamaProcessInfo? GetProcess(int id)
    {
        if (id <= 0) return null;
        try
        {
            using var process = Process.GetProcessById(id);
            string? path = null;
            try { path = process.MainModule?.FileName; }
            catch { /* elevated or foreign-user process: the path stays unknown */ }
            return new OllamaProcessInfo(id, process.ProcessName, path, ParentId(id));
        }
        catch (ArgumentException) { return null; }          // already exited
        catch (InvalidOperationException) { return null; }  // exited while being read
    }

    private static int ParentId(int id)
    {
        using var searcher = new ManagementObjectSearcher($"SELECT ParentProcessId FROM Win32_Process WHERE ProcessId = {id}");
        using var rows = searcher.Get();
        foreach (var row in rows)
            using (row)
                return Convert.ToInt32(row["ParentProcessId"]);
        return 0;
    }

    public IReadOnlyList<int> FindProcesses(string name)
    {
        var processes = Process.GetProcessesByName(name);
        var ids = processes.Select(p => p.Id).ToList();
        foreach (var process in processes) process.Dispose();
        return ids;
    }

    public string? FindExecutable(string fileName)
    {
        var installed = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama");
        // The installer adds a custom install folder (/DIR=...) to PATH as well.
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(f => f.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Prepend(installed);
        return folders.Select(f => Path.Combine(f, fileName)).FirstOrDefault(File.Exists);
    }

    public bool FileExists(string path) => File.Exists(path);

    public void Start(OllamaLaunch launch)
    {
        var info = new ProcessStartInfo(launch.FileName, launch.Arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = launch.WorkingDirectory ?? Path.GetDirectoryName(launch.FileName) ?? "",
        };
        if (launch.Host is not null) info.Environment["OLLAMA_HOST"] = launch.Host;
        using var process = Process.Start(info);
    }

    public void KillTree(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            process.Kill(entireProcessTree: true);
        }
        catch (ArgumentException) { /* already gone */ }
    }

    public async Task<bool> IsRespondingAsync(string endpoint, CancellationToken ct)
    {
        try
        {
            using var client = new OllamaClient(endpoint, TimeSpan.FromSeconds(2));
            return await client.GetVersionAsync(ct).ConfigureAwait(false) is not null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return false; } // probe timeout
    }
}
