using System.Collections.Generic;
using LLM_Pilot.Core.Ollama;
using Xunit;

namespace LLM_Pilot.Tests;

public class VramEstimateTests
{
    private const long GiB = 1024L * 1024 * 1024;
    private static readonly OllamaMemorySettings Defaults = new();

    private static string Show(string extra = "", string root = "") => $$"""
        { {{root}} "capabilities": ["completion"], "model_info": { "general.architecture": "llama", "llama.block_count": 32,
          "llama.attention.head_count": 32, "llama.attention.head_count_kv": 8, "llama.embedding_length": 4096, {{extra}}
          "llama.context_length": 131072 } }
        """;

    [Fact]
    public void Llama_8b_needs_128_KiB_of_context_memory_per_token()
    {
        var facts = ModelMemoryFacts.Parse(Show());
        Assert.Equal(128 * 1024, facts.KvBytesPerToken);
        var estimate = VramEstimate.Compute(facts, 5 * GiB, 12 * GiB, 11 * GiB, 0, Defaults)!;
        Assert.Equal(4096, estimate.ContextTokens);
        Assert.Equal(GiB / 2, estimate.ContextBytes);
        Assert.Equal(6 * GiB, estimate.TotalBytes);
        Assert.Equal(VramFit.Fits, estimate.Fit);
        Assert.Equal(45056, estimate.LargestContext); // 5.5 GiB left for context
    }

    [Theory]
    [InlineData(6, 0, VramFit.Fits)]
    [InlineData(2, 4, VramFit.FitsAfterUnload)]
    [InlineData(2, 3, VramFit.TooLarge)]
    public void Memory_of_loaded_models_counts_as_available(long free, long held, VramFit expected)
        => Assert.Equal(expected, VramEstimate.Compute(ModelMemoryFacts.Parse(Show()), 5 * GiB, 12 * GiB, free * GiB, held * GiB, Defaults)!.Fit);

    [Theory]
    [InlineData(8, 4096)]
    [InlineData(24, 32768)]
    [InlineData(48, 262144)]
    public void Default_context_follows_the_size_of_the_gpu(long gib, long expected)
        => Assert.Equal(expected, VramEstimate.DefaultContext(gib * GiB));

    [Fact]
    public void A_context_of_the_model_goes_before_the_server_setting_and_neither_exceeds_the_model()
    {
        var settings = new OllamaMemorySettings(ContextLength: 1_000_000);
        var own = ModelMemoryFacts.Parse(Show(root: "\"parameters\": \"stop    \\\"x y\\\"\\nnum_ctx                        16384\","));
        Assert.Equal(16384, VramEstimate.Compute(own, GiB, 24 * GiB, 24 * GiB, 0, settings)!.ContextTokens);
        Assert.Equal(131072, VramEstimate.Compute(ModelMemoryFacts.Parse(Show()), GiB, 24 * GiB, 24 * GiB, 0, settings)!.ContextTokens);
        Assert.Equal(8192, ModelMemoryFacts.Parse(Show(root: "\"serving_context_length\": 8192,")).FixedContext);
    }

    [Fact]
    public void Explicit_key_length_and_lists_per_layer_are_used()
    {
        var facts = ModelMemoryFacts.Parse(Show("\"llama.attention.key_length\": 256, \"llama.attention.value_length\": 256,").Replace("\"llama.attention.head_count_kv\": 8", "\"llama.attention.head_count_kv\": [8, 4]"));
        Assert.Equal(32 * 6 * 512 * 2, facts.KvBytesPerToken);
    }

    [Fact]
    public void Server_settings_come_from_the_environment()
    {
        var environment = new Dictionary<string, string?> { ["OLLAMA_CONTEXT_LENGTH"] = "8192", ["OLLAMA_KV_CACHE_TYPE"] = "q8_0", ["OLLAMA_NUM_PARALLEL"] = "2" };
        Assert.Equal(new OllamaMemorySettings(8192, 1.0625, 2), OllamaMemorySettings.FromEnvironment(environment.GetValueOrDefault));
        Assert.Equal(Defaults, OllamaMemorySettings.FromEnvironment(_ => null));
    }

    [Fact]
    public void Missing_metadata_cloud_models_and_an_unknown_gpu_give_no_estimate()
    {
        Assert.Null(VramEstimate.Compute(ModelMemoryFacts.Parse("{}"), GiB, 24 * GiB, 24 * GiB, 0, Defaults));
        Assert.Null(VramEstimate.Compute(ModelMemoryFacts.Parse("{\"remote_host\":\"https://ollama.com\"}"), GiB, 24 * GiB, 24 * GiB, 0, Defaults));
        Assert.Null(VramEstimate.Compute(ModelMemoryFacts.Parse(Show()), GiB, 0, 0, 0, Defaults));
    }

    [Fact]
    public void A_model_larger_than_the_gpu_has_no_fitting_context()
        => Assert.Equal(0, VramEstimate.Compute(ModelMemoryFacts.Parse(Show()), 40 * GiB, 24 * GiB, 23 * GiB, 0, Defaults)!.LargestContext);
}
