using System.Text.Json;

namespace LLM_Pilot.Core.Ollama;

/// <summary>
/// Finds the name of a model by the file its runner has loaded. Ollama starts a runner with the path of a blob
/// ("...\models\blobs\sha256-..."), and the manifests next to it name the models that use this blob.
/// </summary>
public sealed class OllamaModelNames
{
    private readonly Dictionary<string, IReadOnlyList<string>> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// One of <paramref name="loaded"/> when it uses the file, otherwise the first name found; null when there is none.
    /// </summary>
    public string? Find(string? modelPath, IReadOnlyCollection<string> loaded)
    {
        if (string.IsNullOrEmpty(modelPath)) return null;
        if (!_known.TryGetValue(modelPath, out var names))
        {
            try { names = Read(modelPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { names = Array.Empty<string>(); }
            _known[modelPath] = names;
        }
        return names.FirstOrDefault(n => loaded.Contains(n, StringComparer.OrdinalIgnoreCase)) ?? names.FirstOrDefault();
    }

    private static IReadOnlyList<string> Read(string modelPath)
    {
        var blob = Path.GetFileName(modelPath);
        var root = Path.GetDirectoryName(Path.GetDirectoryName(modelPath));
        if (root is null || !blob.StartsWith("sha256-", StringComparison.OrdinalIgnoreCase)) return Array.Empty<string>();
        var manifests = Path.Combine(root, "manifests");
        if (!Directory.Exists(manifests)) return Array.Empty<string>();
        var digest = "sha256:" + blob["sha256-".Length..];
        return Directory.EnumerateFiles(manifests, "*", SearchOption.AllDirectories)
            .Where(file => UsesModel(file, digest))
            .Select(file => Name(Path.GetRelativePath(manifests, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
            .OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool UsesModel(string file, string digest)
    {
        try
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(file));
            return manifest.RootElement.GetProperty("layers").EnumerateArray().Any(layer =>
                layer.GetProperty("mediaType").GetString() == "application/vnd.ollama.image.model"
                && string.Equals(layer.GetProperty("digest").GetString(), digest, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>registry / namespace / model / tag, shortened the way Ollama shows it.</summary>
    private static string? Name(string[] parts)
    {
        if (parts.Length < 4) return null;
        var name = parts[^2] + ":" + parts[^1];
        var origin = string.Join('/', parts[..^2]);
        if (origin.Equals("registry.ollama.ai/library", StringComparison.OrdinalIgnoreCase)) return name;
        const string registry = "registry.ollama.ai/";
        return (origin.StartsWith(registry, StringComparison.OrdinalIgnoreCase) ? origin[registry.Length..] : origin) + "/" + name;
    }
}
