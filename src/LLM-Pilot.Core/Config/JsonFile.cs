using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace LLM_Pilot.Core.Config;

/// <summary>
/// The one way JSON files of the application are read and written. A file that cannot be parsed is kept as
/// "&lt;path&gt;.defekt". A file that cannot be opened (locked by a virus scanner or a backup) is never overwritten
/// by this process, because the application then runs without its content.
/// </summary>
public static class JsonFile
{
    private const int Attempts = 10;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly ConcurrentDictionary<string, bool> Unread = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Names of the files that could not be opened and are therefore not saved until the next start.</summary>
    public static IReadOnlyList<string> Protected => Unread.Keys.Select(p => Path.GetFileName(p)!).Order().ToList();

    /// <summary>Path of a file in %APPDATA%\LLM-Pilot.</summary>
    public static string InAppData(string name) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LLM-Pilot", name);

    /// <summary>
    /// Returns null when the file is missing, unreadable or corrupt. <paramref name="prepare"/> repairs the content;
    /// a failure there counts as a corrupt file.
    /// </summary>
    public static T? Read<T>(string path, JsonSerializerOptions? options = null, Action<T>? prepare = null) where T : class
    {
        var full = Path.GetFullPath(path);
        Unread.TryRemove(full, out _);
        string? text;
        try { text = ReadText(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Unread[full] = true;
            return null;
        }
        if (text is null) return null;
        try
        {
            var value = JsonSerializer.Deserialize<T>(text, options);
            if (value is not null) prepare?.Invoke(value);
            return value;
        }
        catch (Exception)
        {
            try { File.Copy(full, full + ".defekt", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Unread[full] = true; }
            return null;
        }
    }

    /// <summary>A lock usually lasts only moments, so opening is tried for about a second. Null = no such file.</summary>
    private static string? ReadText(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return File.ReadAllText(path); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            catch (Exception ex) when (attempt < Attempts && (ex is IOException or UnauthorizedAccessException)) { Thread.Sleep(RetryDelay); }
        }
    }

    public static void Write<T>(string path, T value, JsonSerializerOptions? options = null)
        => WriteText(path, JsonSerializer.Serialize(value, options));

    /// <summary>
    /// Replaces the file in one step. The content is on the disk before the rename, so a power failure leaves the
    /// old or the new file, never an empty one.
    /// </summary>
    public static void WriteText(string path, string json)
    {
        var full = Path.GetFullPath(path);
        if (Unread.ContainsKey(full) && File.Exists(full)) throw new IOException(NotReadMessage);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(json));
            stream.Flush(flushToDisk: true);
        }
        File.Move(tmp, full, overwrite: true);
    }

    public const string NotReadMessage = "The file could not be read at the start and is not overwritten. Please restart LLM-PILOT.";
}
