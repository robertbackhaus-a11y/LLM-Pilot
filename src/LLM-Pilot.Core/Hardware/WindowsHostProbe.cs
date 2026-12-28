using System.Diagnostics;
using System.Management;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using LLM_Pilot.Core.Network;
using LLM_Pilot.Core.Ollama;
using Microsoft.Win32.SafeHandles;

namespace LLM_Pilot.Core.Hardware;

/// <summary>Windows implementation of <see cref="IHostProbe"/>. Needs no administrator rights and no driver.</summary>
public sealed partial class WindowsHostProbe : IHostProbe
{
    private const string LlamaServer = "llama-server";
    private const string OllamaProcess = "ollama";
    private const string BasaltProcess = "basalt";

    // The runner is always on this computer; a configured proxy must not see the request.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };

    /// <summary>Parent and command line never change, so WMI is asked once per process.</summary>
    private readonly Dictionary<int, (int Parent, string CommandLine)> _details = new();
    private bool _noThermalZone;

    public OllamaProcesses? FindOllama(string endpoint)
    {
        if (!OllamaServerControl.TryParse(endpoint, out var address, out var port)) return null;
        if (TcpTableNative.FindListener(address, port) is not int server) return null;

        var servers = Pids(OllamaProcess);
        if (!servers.Contains(server)) return null; // Docker, WSL or a proxy answers on this port
        var llama = Pids(LlamaServer);
        var candidates = llama.Concat(servers).Where(pid => pid != server).ToList();
        foreach (var gone in _details.Keys.Except(candidates).ToList()) _details.Remove(gone);

        var runners = new List<OllamaRunner>();
        foreach (var pid in candidates)
        {
            if (Details(pid) is not { } details || details.Parent != server) continue;
            runners.Add(new OllamaRunner(pid, llama.Contains(pid) ? TcpTableNative.FindListeningPort(pid) : null,
                ModelPath(details.CommandLine)));
        }
        return new OllamaProcesses(server, runners);
    }

    public OllamaProcesses? FindBasalt(string endpoint)
    {
        if (!OllamaServerControl.TryParse(endpoint, out var address, out var port)) return null;
        if (TcpTableNative.FindListener(address, port) is not int server) return null;
        var candidates = Pids(BasaltProcess);
        if (candidates.Count == 0) return null; // another program answers on this port
        foreach (var gone in _details.Keys.Except(candidates).ToList()) _details.Remove(gone);
        // The engine is a child of the listening server; the launcher above it is not.
        var engines = candidates.Select(pid => (Pid: pid, Details: Details(pid))).Where(p => p.Details?.Parent == server)
            .Select(p => new OllamaRunner(p.Pid, port, ModelPath(p.Details!.Value.CommandLine))).ToList();
        return new OllamaProcesses(server, engines);
    }

    private static List<int> Pids(string name)
    {
        var processes = Process.GetProcessesByName(name);
        var ids = processes.Select(p => p.Id).ToList();
        foreach (var process in processes) process.Dispose();
        return ids;
    }

    private (int Parent, string CommandLine)? Details(int pid)
    {
        if (_details.TryGetValue(pid, out var known)) return known;
        using var searcher = new ManagementObjectSearcher($"SELECT ParentProcessId, CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
        using var rows = searcher.Get();
        foreach (var row in rows)
            using (row)
                return _details[pid] = (Convert.ToInt32(row["ParentProcessId"]), row["CommandLine"] as string ?? "");
        return null; // already exited
    }

    [GeneratedRegex("""(?:^|\s)"?--model"?(?:\s+|=)(?:"(?<path>[^"]+)"|(?<path>\S+))""")]
    private static partial Regex ModelArgument();

    internal static string? ModelPath(string commandLine)
        => ModelArgument().Match(commandLine) is { Success: true } match ? match.Groups["path"].Value : null;

    public string? ReadSlots(int port)
    {
        using var response = Http.Send(new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/slots"));
        if (!response.IsSuccessStatusCode) return null;
        using var reader = new StreamReader(response.Content.ReadAsStream());
        return reader.ReadToEnd();
    }

    public (long WorkingSet, long Private)? Memory(int pid)
    {
        using var process = Process.GetProcessById(pid);
        return (process.WorkingSet64, process.PrivateMemorySize64);
    }

    public string DefaultModelFolder
        => Environment.GetEnvironmentVariable("OLLAMA_MODELS") is { Length: > 0 } folder ? folder.Trim('"')
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models");

    public (long Free, long Total)? DriveSpace(string root)
    {
        var drive = new DriveInfo(root);
        return drive.IsReady ? (drive.AvailableFreeSpace, drive.TotalSize) : null;
    }

    public (long Used, long Total)? PageFiles()
    {
        long used = 0, total = 0;
        bool ok = EnumPageFilesW((IntPtr _, ref PageFileInformation info, IntPtr _) =>
        {
            used += (long)info.TotalInUse * Environment.SystemPageSize;
            total += (long)info.TotalSize * Environment.SystemPageSize;
            return true;
        }, IntPtr.Zero);
        return ok ? (used, total) : null;
    }

    public long? DriveBytesRead(string root)
    {
        if (root.Length < 2 || root[1] != ':') return null; // network share
        // Access 0 is enough to query the counters and needs no administrator rights.
        using var volume = CreateFileW($@"\\.\{root[0]}:", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (volume.IsInvalid) return null;
        var counters = new byte[88]; // DISK_PERFORMANCE; BytesRead is its first member
        return DeviceIoControl(volume, IoctlDiskPerformance, IntPtr.Zero, 0, counters, counters.Length, out _, IntPtr.Zero)
            ? BitConverter.ToInt64(counters, 0) : null;
    }

    public double? ThermalZoneCelsius()
    {
        if (_noThermalZone) return null;
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT HighPrecisionTemperature FROM Win32_PerfRawData_Counters_ThermalZoneInformation");
            using var rows = searcher.Get();
            double? hottest = null;
            foreach (var row in rows)
                using (row)
                    if (row["HighPrecisionTemperature"] is { } raw && Convert.ToDouble(raw) is > 0 and var tenthsOfKelvin)
                        hottest = Math.Max(hottest ?? double.MinValue, tenthsOfKelvin / 10 - 273.15);
            _noThermalZone = hottest is null; // many desktop boards have none; do not ask again
            return hottest;
        }
        catch (ManagementException) { _noThermalZone = true; return null; }
    }

    private const uint IoctlDiskPerformance = 0x70020;
    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct PageFileInformation
    {
        public uint Size;
        public uint Reserved;
        public nuint TotalSize;
        public nuint TotalInUse;
        public nuint PeakUsage;
    }

    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool PageFileCallback(IntPtr context, ref PageFileInformation info, IntPtr fileName);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumPageFilesW(PageFileCallback callback, IntPtr context);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize,
        byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
