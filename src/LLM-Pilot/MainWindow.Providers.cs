using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Config;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot;

/// <summary>One tile of the status card.</summary>
public sealed record ProviderTile(string Name, string Endpoint, bool Active, bool Online, string StateText)
{
    public string ActiveText => Active ? Strings.Get("ACTIVE") : "";
    public string Label => $"{Name}, {StateText}" + (Active ? ", " + ActiveText : "");
    public string Tip => Active ? Endpoint : $"{Endpoint}\n{Strings.Get("Click to use this backend for the dashboard and analytics")}";
}

/// <summary>The active model server and the tiles that switch between the configured ones.</summary>
public partial class MainWindow
{
    private readonly ObservableCollection<ProviderTile> _providers = new();

    private BackendKind ActiveKind => BackendKinds.Resolve(_config.BackendKind);
    private bool IsBasalt => ActiveKind == BackendKind.Basalt;
    private string BackendName => BackendKinds.Describe(ActiveKind);

    /// <summary>The texts are written for Ollama; its name is the only difference for another server.</summary>
    private string BackendText(string key) => IsBasalt ? Strings.Get(key).Replace("Ollama", BackendName) : Strings.Get(key);

    private IModelServerClient NewClient(string endpoint, TimeSpan timeout) => BackendFactory.CreateClient(_config.BackendKind, endpoint, timeout);

    private void RenderProviders(OllamaStatus active)
    {
        ProviderList.ItemsSource ??= _providers;
        var tiles = _config.Backends.Select(b =>
        {
            var name = ProviderName(b);
            if (b.Active && PrimaryIsSupported)
                return Tile(name, b.Endpoint, true, active.State == OllamaState.Online, active.State == OllamaState.Unknown, active.Loaded.Count);
            var other = _backendMonitors.FirstOrDefault(m => SameBackend(m.Endpoint, b.Endpoint))?.Latest;
            return Tile(name, b.Endpoint, b.Active, other?.State == BackendState.Online,
                other is null or { State: BackendState.Unknown }, other?.Loaded.Count ?? 0);
        }).ToList();

        // Only changed tiles are replaced; a new button would lose a click that has just begun.
        while (_providers.Count > tiles.Count) _providers.RemoveAt(_providers.Count - 1);
        for (int i = 0; i < tiles.Count; i++)
        {
            if (i == _providers.Count) _providers.Add(tiles[i]);
            else if (_providers[i] != tiles[i]) _providers[i] = tiles[i];
        }
    }

    private static string ProviderName(LLM_Pilot.Core.Models.BackendEndpointConfig backend)
    {
        var name = BackendKinds.Describe(BackendKinds.Resolve(backend.Kind));
        return backend.Name.Trim().Length > 0 ? name + " · " + backend.Name.Trim() : name;
    }

    private static ProviderTile Tile(string name, string endpoint, bool active, bool online, bool unknown, int loaded)
        => new(name, endpoint, active, online, unknown ? Strings.Get("not probed yet")
            : online ? "online · " + Strings.Get("{0} loaded", loaded) : "offline");

    private void Provider_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string endpoint }) return;
        if (_config.Backends.FirstOrDefault(b => b.Active) is { } current && SameBackend(current.Endpoint, endpoint)) return;
        // Requests under way would continue on the old server and be shown as values of the new one.
        if (_benchmarkCts is not null || _inference.ActiveCount > 0) { FooterText.Text = Strings.Get("A measurement is already running."); return; }
        if (_pull is not null) { FooterText.Text = Strings.Get("Another download is still running."); return; }
        if (_serverBusy) return;

        var updated = ConfigStore.Clone(_config);
        foreach (var backend in updated.Backends) backend.Active = SameBackend(backend.Endpoint, endpoint);
        ConfigStore.MigrateBackends(updated);
        OnSettingsApplied(updated);
        FooterText.Text = Strings.Get("Active backend: {0}", BackendName);
    }
}
