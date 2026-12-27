using System.Net.Http;
using System.Text.Json;

namespace LLM_Pilot.Core.Updates;

/// <summary>
/// Asks GitHub for the newest published release. Nothing is downloaded or installed, and the request contains
/// nothing but the program name. Drafts and pre-releases are never returned by this address.
/// </summary>
public static class UpdateCheck
{
    public const string LatestReleaseApi = "https://api.github.com/repos/robertbackhaus-a11y/LLM-Pilot/releases/latest";
    /// <summary>Page shown to the user. A fixed address, so that no answer can lead to another site.</summary>
    public const string DownloadPage = "https://github.com/robertbackhaus-a11y/LLM-Pilot/releases/latest";

    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    /// <summary>Wait after a failed check, for example while the PC is offline.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    /// <summary>Version of the newest release, or null when it could not be read.</summary>
    public static async Task<Version?> GetLatestAsync(HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LLM-Pilot"); // GitHub refuses requests without a name
            using var doc = JsonDocument.Parse(await client.GetStringAsync(LatestReleaseApi, ct).ConfigureAwait(false));
            return doc.RootElement.TryGetProperty("tag_name", out var tag) ? Parse(tag.GetString()) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>"v1.3.0" as a version; null for anything else, such as a pre-release name.</summary>
    public static Version? Parse(string? tag)
        => Version.TryParse((tag ?? "").Trim().TrimStart('v', 'V'), out var version) ? Normalize(version) : null;

    public static bool IsNewer(Version? latest, Version? installed)
        => latest is not null && installed is not null && Normalize(latest) > Normalize(installed);

    /// <summary>Three parts, because a missing part counts as less than 0 and 1.3.0.0 would be newer than 1.3.0.</summary>
    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
}
