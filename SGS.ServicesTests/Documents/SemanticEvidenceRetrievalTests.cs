using System.Text.Json;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Models;
using SGS.Experiments.Retrieval;
using SGS.Experiments.Serialization;

namespace SGS.ServicesTests.Documents;

public sealed class SemanticEvidenceRetrievalTests
{
    [Fact]
    public async Task Cosine_similarity_is_normalized_and_search_is_document_scoped()
    {
        var index = new InMemoryEvidenceVectorIndex();
        await index.ReplaceAsync("a", [new("opposite", [-1, 0]), new("near", [10, 1]), new("other", [0, 2])], default);
        await index.ReplaceAsync("b", [new("foreign", [1, 0])], default);

        var hits = await index.SearchAsync("a", [3, 0], 3, default);
        Assert.Equal(new[] { "near", "other", "opposite" }, hits.Select(hit => hit.ChunkId));
        Assert.InRange(hits[0].Similarity, 0.99, 1);
        Assert.Equal(-1d, hits[2].Similarity, 6);
        Assert.DoesNotContain(hits, hit => hit.ChunkId == "foreign");
    }

    [Fact]
    public async Task Ties_are_stable_and_replacing_one_scope_does_not_affect_another()
    {
        var index = new InMemoryEvidenceVectorIndex();
        await index.ReplaceAsync("a", [new("z", [1, 0]), new("a", [1, 0])], default);
        await index.ReplaceAsync("b", [new("b", [1, 0])], default);
        Assert.Equal("a", Assert.Single(await index.SearchAsync("a", [1, 0], 1, default)).ChunkId);
        await index.ReplaceAsync("a", [new("new", [1, 0])], default);
        Assert.Equal("new", Assert.Single(await index.SearchAsync("a", [1, 0], 1, default)).ChunkId);
        Assert.Equal("b", Assert.Single(await index.SearchAsync("b", [1, 0], 1, default)).ChunkId);
    }

    [Fact]
    public async Task Invalid_vectors_and_unknown_scopes_are_rejected()
    {
        var index = new InMemoryEvidenceVectorIndex();
        await Assert.ThrowsAsync<InvalidDataException>(() => index.ReplaceAsync("a", [new("zero", [0, 0])], default));
        await Assert.ThrowsAsync<InvalidDataException>(() => index.ReplaceAsync("a", [new("bad", [float.NaN, 1])], default));
        await Assert.ThrowsAsync<InvalidDataException>(() => index.ReplaceAsync("a", [new("a", [1, 0]), new("b", [1])], default));
        await Assert.ThrowsAsync<InvalidDataException>(() => index.SearchAsync("missing", [1, 0], 1, default));
    }

    [Fact]
    public void Prepared_ranking_cannot_be_reused_for_changed_query_or_document()
    {
        var (_, rubric, submission) = Fixture();
        var query = new EvidenceQuery("ospf", rubric.Criteria[0].Description, ["neighbor"], rubric.Id);
        var retriever = new SemanticEvidenceRetriever([new(query, submission.Chunks, [new("c2", 0.9)])], 1);
        Assert.Equal("c2", Assert.Single(retriever.Retrieve(submission.Chunks, query, 1).Chunks).Chunk.ChunkId);
        Assert.Equal(RetrievalStatus.InvalidSources, retriever.Retrieve(submission.Chunks, query with { Description = "Changed" }, 1).Status);
        var altered = submission.Chunks.Select(chunk => chunk with { Text = "Changed" }).ToArray();
        Assert.Equal(RetrievalStatus.InvalidSources, retriever.Retrieve(altered, query, 1).Status);
        Assert.Equal(RetrievalStatus.InvalidSources, retriever.Retrieve(submission.Chunks, query with { CaseId = "foreign" }, 1).Status);
    }

    [Fact]
    public async Task Frozen_embeddings_feed_existing_benchmark_and_preserve_canonical_evidence()
    {
        var (dataset, rubric, submission) = Fixture();
        string path = Path.GetTempFileName();
        try
        {
            var snapshot = Snapshot();
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(snapshot, BenchmarkJson.Options));
            var semantic = await SemanticRetrievalPreparation.LoadAsync(dataset, "snapshot", path, 1);
            var context = EvidenceContextSelector.Create(EvidenceRetrievalModes.Semantic, 1, semantic.Retriever)!
                .Select(rubric, submission);
            Assert.Equal(EvidenceRetrievalModes.Semantic, context.Trace.EffectiveMode);
            Assert.Equal(submission.Sources[1].Text, context.Text);
            Assert.Equal("p2", Assert.Single(EvidenceSourceResolver.Resolve("FULL", context.Chunks, submission.Sources)).SourceId);

            var passage = new AnnotatedPassage("p2", 0, submission.Sources[1].Text.Length, submission.Sources[1].Text);
            var annotations = new PassageAnnotations("snapshot", "Synthetic labels", [new("case", "ospf", [passage])]);
            var report = RetrievalBenchmark.Run(dataset, annotations, "snapshot", "annotations", 1, semantic: semantic);
            Assert.Equal(3, report.Rows.Count);
            Assert.Equal(1d, report.Rows.Single(row => row.Mode == EvidenceRetrievalModes.Semantic).RankedRecall);
            Assert.Equal(1, report.Semantic!.Searches);

            await Assert.ThrowsAsync<InvalidDataException>(() => SemanticRetrievalPreparation.LoadAsync(dataset, "changed", path, 1));
            var missing = snapshot with { Documents = [snapshot.Documents[0] with { Queries = [] }] };
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(missing, BenchmarkJson.Options));
            await Assert.ThrowsAsync<InvalidDataException>(() => SemanticRetrievalPreparation.LoadAsync(dataset, "snapshot", path, 1));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static EmbeddingSnapshot Snapshot() => new("snapshot", "synthetic-model", "revision",
        SemanticRetrievalPreparation.InputFormat, 2, 512, 20, 0, "test", [new("case",
            [new("c1", [0, 1]), new("c2", [1, 0])], [new("ospf", [1, 0])])]);

    private static (PreparedDataset Dataset, BenchmarkCase Rubric, PreparedCase Submission) Fixture()
    {
        var rubric = new BenchmarkCase("case", WorkType.Laboratory, "Explain the lab.", 10,
            [new("ospf", "OSPF adjacency", 10, 1, [new("neighbors", ["neighbor"], true)])],
            new(ReferenceKind.Synthetic, 5, "Synthetic fixture only."), SubmissionText: "Fixture");
        var sources = new DocumentSource[]
        {
            new("p1", 1, "OSPF unrelated assignment wording and a long irrelevant introductory paragraph.", SourceExtractionStatus.Extracted),
            new("p2", 2, "Adjacency state: FULL.", SourceExtractionStatus.Extracted)
        };
        var blocks = sources.Select((source, i) => new DocumentBlock($"b{i}", DocumentContentKind.Paragraph,
            source.Text, "Section", source.SourceId, 0)).ToArray();
        var chunks = sources.Select((source, i) => new DocumentChunk($"c{i + 1}", "doc", source.Text, "Section",
            new Utf8TokenEstimator().Estimate(source.Text), [new($"b{i}", source.SourceId, source.PageNumber, 0, source.Text.Length)])).ToArray();
        var submission = new PreparedCase("case", "hash", string.Join("\n\n", sources.Select(source => source.Text)),
            ExtractionStatus.Complete, [], sources, chunks, Blocks: blocks);
        return (new(new("fixture", "1", [rubric]), "manifest", "ocr", "eng", [submission]), rubric, submission);
    }
}
