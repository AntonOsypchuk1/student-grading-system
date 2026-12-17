using Microsoft.Extensions.Configuration;
using SGS.DocumentProcessing.Service.Extraction;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.DocumentProcessingTests;

public sealed class LiveVisualEvidenceProfileTests
{
    [Fact]
    public void Enabling_recognition_changes_snapshot_identity()
    {
        Assert.NotEqual(Create(false).Id, Create(true).Id);
    }

    [Fact]
    public void Changing_route_or_budget_changes_snapshot_identity_but_rotating_key_does_not()
    {
        var profile = Create(true);
        Assert.NotEqual(profile.Id, Create(true, budget: 4).Id);
        Assert.NotEqual(profile.Id, Create(true, model: "openai/another-model").Id);
        Assert.NotEqual(profile.Id, Create(true, provider: "another-provider").Id);
        Assert.Equal(profile.Id, Create(true, key: "rotated-test-key").Id);
    }

    [Fact]
    public void Ukrainian_prompt_changes_snapshot_identity_and_preserves_english_profile()
    {
        Assert.NotEqual(Create(true).Id, Create(true, language: "uk").Id);
        Assert.Equal(Create(true, language: "uk").Id, Create(true, language: "ua").Id);
        Assert.Equal(Create(true).Id, Create(true, language: "en").Id);
        Assert.Equal(VisualRecognitionClient.PrecisionPrompt, VisualRecognitionClient.PromptForLanguage("en"));
        Assert.Contains("in Ukrainian", VisualRecognitionClient.PromptForLanguage("uk"));
        Assert.Contains("Preserve literal labels", VisualRecognitionClient.PromptForLanguage("uk"));
        Assert.Throws<ArgumentException>(() => Create(true, language: "invalid"));
    }

    [Fact]
    public void Enabled_recognition_requires_credentials_and_bounded_budget()
    {
        Assert.Throws<InvalidOperationException>(() => Create(true, key: ""));
        Assert.Throws<InvalidOperationException>(() => Create(true, budget: 0));
        Assert.Throws<InvalidOperationException>(() => Create(true, budget: 13));
        _ = Create(false, key: "");
    }

    [Fact]
    public void Live_and_frozen_modes_cannot_be_enabled_together()
    {
        Assert.Throws<InvalidOperationException>(() => Create(true, cachePath: "unused.json"));
    }

    private static ExtractionProfile Create(bool enabled, int budget = 8,
        string model = "openai/gpt-4.1-mini", string provider = "openai",
        string key = "test-key", string? cachePath = null, string language = "en") => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DocumentVisualEvidence:Enabled"] = enabled.ToString(),
            ["DocumentVisualEvidence:Model"] = model,
            ["DocumentVisualEvidence:Language"] = language,
            ["DocumentVisualEvidence:Provider"] = provider,
            ["DocumentVisualEvidence:MaxRequestsPerDocument"] = budget.ToString(),
            ["DocumentVisualEvidence:ApiKey"] = key,
            ["DocumentVisualEvidence:CachePath"] = cachePath
        }).Build());
}
