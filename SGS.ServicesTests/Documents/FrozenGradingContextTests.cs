using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Models;
using SGS.Experiments.Serialization;
using SGS.Evidence;
using SGS.Grading;

namespace SGS.ServicesTests.Documents;

public sealed class FrozenGradingContextTests
{
    private const string PreparedPathVariable = "SGS_FROZEN_PREPARED_PATH";
    private const string RunPathVariable = "SGS_FROZEN_RUN_PATH";
    private const string PreparedSha256 = "b364dfa1a368d77450d2429a83b5e7fe7e96feceb708a99500ccc937deddd851";
    private const string ManifestSha256 = "ce593532ed429e51abdaf3d02cc9ce8a94bed4f940103e920d03be944ca42870";
    private const string RubricSha256 = "a75b88feb3b41be9e99df5912c32ece9aa26a4b2c11cff88e1eef369cd670b17";

    // The private snapshot and original run metadata are intentionally not committed.
    // This test is opt-in and must pass (not skip) at the migration checkpoint.
    [FrozenArtifactsFact]
    public void Frozen_contexts_match_the_archived_grading_run()
    {
        string preparedPath = RequiredPath(PreparedPathVariable);
        string runPath = RequiredPath(RunPathVariable);
        byte[] preparedBytes = File.ReadAllBytes(preparedPath);
        Assert.Equal(PreparedSha256, Sha256(preparedBytes));

        var prepared = JsonSerializer.Deserialize<PreparedDataset>(preparedBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Missing frozen prepared dataset.");
        Assert.Equal(ManifestSha256, prepared.ManifestSha256);
        Assert.Equal(12, prepared.Submissions.Count);

        using var run = JsonDocument.Parse(File.ReadAllBytes(runPath));
        var metadata = run.RootElement;
        Assert.Equal(PreparedSha256, metadata.GetProperty("preparedSha256").GetString());
        Assert.Equal(ManifestSha256, metadata.GetProperty("manifestSha256").GetString());
        Assert.Equal(RubricSha256, metadata.GetProperty("atomicRubricFileSha256").GetString());
        Assert.Equal(Sha256(Encoding.UTF8.GetBytes(PageInputContract.StructuredPrompt)),
            metadata.GetProperty("baselinePromptSha256").GetString());
        Assert.Equal(StructuredEvidenceFormat.Profile, metadata.GetProperty("evidenceFormat").GetString());

        var expected = metadata.GetProperty("cases").EnumerateArray()
            .ToDictionary(c => c.GetProperty("caseId").GetString()!, StringComparer.Ordinal);
        Assert.Equal(12, expected.Count);
        Assert.Equal(expected.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            prepared.Submissions.Select(s => s.CaseId).OrderBy(id => id, StringComparer.Ordinal).ToArray());

        foreach (var submission in prepared.Submissions)
        {
            var original = expected[submission.CaseId];
            int pages = submission.Sources.Select(s => s.PageNumber ?? 0).DefaultIfEmpty().Max();
            Assert.True(pages > 0, $"{submission.CaseId}: invalid page count.");
            var input = PageInputComparison.BuildTextInput(submission, pages, structuredEvidence: true);
            Assert.True(input.Failure is null, $"{submission.CaseId}: {input.Failure}");
            Assert.Equal(original.GetProperty("pageCount").GetInt32(), input.PageCount);
            Assert.Equal(original.GetProperty("sourceSha256").GetString(), submission.SourceSha256);
            byte[] context = Encoding.UTF8.GetBytes(input.Text);
            Assert.True(original.GetProperty("contextSha256").GetString() == Sha256(context),
                $"{submission.CaseId}: canonical grading context differs from the frozen run.");
            Assert.Equal(original.GetProperty("characters").GetInt32(), input.Text.Length);
            Assert.Equal(original.GetProperty("documentUtf8Bytes").GetInt32(), context.Length);
            Assert.Equal(original.GetProperty("fragmentCount").GetInt32(), EvidenceFragmentCatalog.Create(input.Text).Count);
        }
    }

    private static string RequiredPath(string variable)
    {
        string? path = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new InvalidOperationException($"Set {variable} to an existing absolute artifact path.");
        }

        return path;
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public sealed class FrozenArtifactsFactAttribute : FactAttribute
    {
        public FrozenArtifactsFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PreparedPathVariable)) &&
                string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(RunPathVariable)))
            {
                Skip = $"Set {PreparedPathVariable} and {RunPathVariable} to run the private frozen-artifact check.";
            }
        }
    }
}
