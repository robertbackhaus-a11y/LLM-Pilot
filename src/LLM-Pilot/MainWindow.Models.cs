using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using LLM_Pilot.Core.Backends;
using LLM_Pilot.Core.Ollama;

namespace LLM_Pilot;

/// <summary>Model table: downloading, updating and deleting models, and the VRAM estimate for models that are not loaded.</summary>
public partial class MainWindow
{
    private CancellationTokenSource? _pull;
    /// <summary>Metadata per model version; it only changes together with the digest.</summary>
    private readonly Dictionary<string, ModelMemoryFacts> _memoryFacts = new();
    private bool _loadingFacts;

    private static string FactsKey(OllamaInstalledModel model) => model.DisplayName + "|" + model.Digest;

    /// <summary>Replaces only changed rows. A rebuilt row gets new buttons, and a click that has just begun would be lost.</summary>
    private void UpdateModelRows(OllamaStatus status)
    {
        var rows = BuildModelRows(status);
        var gpus = _hardware.Latest.Gpus;
        // Ollama splits a model across all GPUs; the memory of another computer is unknown.
        var total = !IsBasalt && OllamaServerControl.IsLocal(_config.OllamaEndpoint) ? gpus.Sum(g => (long)(g.VramTotalBytes ?? 0)) : 0;
        if (total > 0)
        {
            var free = gpus.Sum(g => (long)(g.VramFreeBytes ?? 0));
            var settings = OllamaMemorySettings.FromEnvironment(ReadServerVariable);
            foreach (var row in rows)
                if (row is { IsLoaded: false, Installed: { } model } && _memoryFacts.TryGetValue(FactsKey(model), out var facts))
                    row.Estimate = VramEstimate.Compute(facts, model.Size, total, free, status.TotalVramBytes, settings);
            if (_view == DashboardView.Backends) LoadMemoryFacts(status);
        }

        while (_models.Count > rows.Count) _models.RemoveAt(_models.Count - 1);
        for (int i = 0; i < rows.Count; i++)
        {
            if (i == _models.Count) _models.Add(rows[i]);
            else if (_models[i].Signature != rows[i].Signature) _models[i] = rows[i];
        }
    }

    /// <summary>The stored value, not the one of this process: the server may have been restarted with a new one.</summary>
    private static string? ReadServerVariable(string name)
        => Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User)
           ?? Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Machine);

    private async void LoadMemoryFacts(OllamaStatus status)
    {
        var missing = status.Installed.Where(m => !_memoryFacts.ContainsKey(FactsKey(m))).ToList();
        if (_loadingFacts || missing.Count == 0) return;
        _loadingFacts = true;
        try
        {
            using var client = new OllamaClient(_config.OllamaEndpoint, TimeSpan.FromSeconds(10));
            foreach (var model in missing)
                _memoryFacts[FactsKey(model)] = await Task.Run(() => client.GetMemoryFactsAsync(model.DisplayName));
        }
        catch { /* server not reachable: the next status tries again */ }
        finally { _loadingFacts = false; }
    }

    private async void Pull_Click(object sender, RoutedEventArgs e)
    {
        var model = PullModelBox.Text.Trim();
        if (model.Length == 0) { PullStatusText.Text = Strings.Get("Enter a model name, for example qwen3:8b."); return; }
        if (await PullAsync(model)) PullModelBox.Text = "";
    }

    private void PullModelBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter && _pull is null) Pull_Click(sender, e);
    }

    private async void UpdateModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string model }) await PullAsync(model);
    }

    private void PullCancel_Click(object sender, RoutedEventArgs e) => _pull?.Cancel();

    /// <summary>Downloads or updates one model; true when it is complete. Only one download runs at a time.</summary>
    private async Task<bool> PullAsync(string model)
    {
        if (_pull is not null) { PullStatusText.Text = Strings.Get("Another download is still running."); return false; }
        if (BackendKinds.Resolve(_config.BackendKind) != BackendKind.Ollama) return false;
        var pull = _pull = new CancellationTokenSource();
        ShowPull(running: true);
        PullStatusText.Text = model;
        var before = Digest(_ollama.Latest, model);
        try
        {
            using var client = new OllamaClient(_config.OllamaEndpoint, TimeSpan.FromSeconds(60));
            // Reports are queued on the UI thread; one that arrives after the end must not overwrite the result.
            var progress = new Progress<PullProgress>(p => { if (_pull == pull) ShowPullProgress(model, p); });
            var result = await Task.Run(() => client.PullModelAsync(model, progress, pull.Token));
            var after = result.Success ? Digest(await Task.Run(() => client.ProbeAsync()), model) : null;
            _pull = null;
            PullStatusText.Text = !result.Success ? $"{Strings.Get("Download failed")}: {model} – {Strings.Message(result.Message)}"
                : string.Format(Strings.Get(before is null ? "{0} was downloaded." : before == after ? "{0} is already up to date." : "{0} was updated."), model);
            return result.Success;
        }
        catch (OperationCanceledException)
        {
            PullStatusText.Text = string.Format(Strings.Get("Download of {0} cancelled. It continues from here when you start it again."), model);
            return false;
        }
        finally
        {
            _pull = null;
            pull.Dispose();
            ShowPull(running: false);
            _ollama.RefreshAsync();
        }
    }

    /// <summary>Ollama adds the tag "latest" to a name without one.</summary>
    private static string? Digest(OllamaStatus status, string model)
    {
        var name = model[(model.LastIndexOf('/') + 1)..].Contains(':') ? model : model + ":latest";
        return status.Installed.FirstOrDefault(m => string.Equals(m.DisplayName, name, StringComparison.OrdinalIgnoreCase))?.Digest;
    }

    private void ShowPull(bool running)
    {
        PullButton.IsEnabled = !running;
        PullCancelButton.Visibility = PullProgressBar.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        PullProgressBar.IsIndeterminate = running;
    }

    private void ShowPullProgress(string model, PullProgress progress)
    {
        // The checksum phase has no progress of its own and takes minutes for a large model.
        var checking = !progress.Status.StartsWith("pulling ", StringComparison.Ordinal);
        PullProgressBar.IsIndeterminate = checking || progress.Percent is null;
        PullProgressBar.Value = progress.Percent ?? 0;
        PullStatusText.Text = checking ? $"{model}: {Strings.Get("checking the download")}"
            : progress.Percent is null ? $"{model}: {Strings.Get("connecting")}"
            : $"{model}: {Fmt.Pct(Math.Floor(progress.Percent.Value))} · {Fmt.Bytes(progress.CompletedBytes)} / {Fmt.Bytes(progress.TotalBytes)}";
    }

    private async void DeleteModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string model }) return;
        if (BackendKinds.Resolve(_config.BackendKind) != BackendKind.Ollama) return;
        var row = _models.FirstOrDefault(m => m.Name == model);
        var question = string.Format(Strings.Get("models.confirmDelete"), model, Fmt.Bytes(row?.Installed?.Size));
        if (MessageBox.Show(this, question, Strings.Get("Delete model"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        using var client = new OllamaClient(_config.OllamaEndpoint, TimeSpan.FromSeconds(60));
        var result = await Task.Run(async () =>
        {
            // Otherwise the deleted model would keep its VRAM until the keep-alive ends.
            if (row?.IsLoaded == true) await client.UnloadModelAsync(model);
            return await client.DeleteModelAsync(model);
        });
        PullStatusText.Text = result.Success
            ? string.Format(Strings.Get("{0} was deleted."), model)
            : $"{Strings.Get("Deleting failed")}: {model} – {Strings.Message(result.Message)}";
        _ollama.RefreshAsync();
    }
}
