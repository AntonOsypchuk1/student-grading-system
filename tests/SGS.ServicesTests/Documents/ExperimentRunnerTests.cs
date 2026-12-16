using System.Text.Json;
using Grpc.Core;
using Google.Protobuf;
using SGS.Grading;
using Moq;
using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Datasets;
using SGS.Experiments.Execution;
using SGS.Experiments.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Serialization;

namespace SGS.ServicesTests.Documents;

public sealed class ExperimentRunnerTests
{
    private static BenchmarkCase Case(string id, double max = 10, double? reference = 5,
        ReferenceKind kind = ReferenceKind.Teacher) => new(id, WorkType.Theoretical, "Explain isolation.", max,
        [new("mechanism", "Describe isolation.", 10, 1, [new("isolation", ["separate"], true)])],
        new(kind, reference, "Reference fixture; not real student data."), SubmissionText: "Processes are separate.");

    private static PreparedDataset Prepared(params BenchmarkCase[] cases) => new(new("fixture", "1", cases), "hash",
        "native", "eng", cases.Select(c => new PreparedCase(c.Id, "source", c.SubmissionText!, ExtractionStatus.Complete,
            [], [], [])).ToArray());

    private static PageComparisonInput Input(PreparedCase submission) =>
        new(PageInputContract.SgsText, submission.Text, ByteString.Empty, 1);

    private static EvaluateDocumentResponse Response(EvaluateDocumentRequest request, double normalized) => new()
    {
        Score = request.MaxScore * normalized, MaxScore = request.MaxScore,
        RiskIndicator = .3, RequiresTeacherReview = true, MethodVersion = GradingStrategies.PageEvidence,
        ModelCall = new ModelCallDiagnostics { TransportComparable = true },
        Criteria = { new HybridCriterionResult
        {
            Id = request.Criteria[0].Id, NormalizedScore = normalized,
            Evidence = { new GradingEvidence
            {
                Source = GradingStrategies.PageSource, NormalizedScore = normalized,
                PageObservations = { new PageObservation { Page = 1, Observation = "Processes are separate." } }
            } }
        } }
    };

    [Fact]
    public async Task Provisional_task_labels_are_validated_compared_and_not_sent_to_service()
    {
        var c = Case("a") with { Reference = new(ReferenceKind.Provisional, 5, "proposal",
            [new("mechanism", 5, "PRIVATE_REFERENCE", [1])]) };
        var prepared = Prepared(c);
        DatasetPreparer.Validate(prepared.Dataset);
        Assert.Throws<InvalidDataException>(() => DatasetPreparer.Validate(new("fixture", "1",
            [c with { Reference = c.Reference with { Score = 7 } }])));
        Assert.Throws<InvalidDataException>(() => DatasetPreparer.Validate(new("fixture", "1",
            [c with { Reference = c.Reference with { Criteria = [new("wrong", 5, "note", [1])] } }])));
        int calls = 0;
        var runner = new ExperimentRunner((request, _) =>
        {
            Assert.DoesNotContain("PRIVATE_REFERENCE", request.ToString());
            var result = Response(request, .8);
            if (calls++ != 0) result.Criteria.Clear();
            return Task.FromResult(result);
        });
        var attempts = new List<EvaluationAttempt>();
        for (int repetition = 1; repetition <= 2; repetition++)
            attempts.Add(await runner.EvaluatePageInputAsync(c, prepared.Submissions[0], Input(prepared.Submissions[0]), repetition));

        Assert.Equal(8, Assert.Single(attempts[0].CriterionComparisons!).Score);
        Assert.Null(Assert.Single(attempts[1].CriterionComparisons!).Score);
        var metrics = ExperimentMetrics.Calculate(attempts)[0];
        Assert.Equal(2, metrics.LabeledTaskAttempts);
        Assert.Equal(1, metrics.ComparedTaskAttempts);
        Assert.Equal(30, metrics.TaskMae!.Value, 8);
    }

    [Fact]
    public void Ablation_removes_only_target_sources_and_preserves_original_blocks()
    {
        var c = Case("a");
        var sources = new DocumentSource[]
        {
            new("native", 1, "Native text", SourceExtractionStatus.Extracted, true),
            new("ocr", 1, "OCR text", SourceExtractionStatus.Extracted) { ImageId = "img" },
            new("diagram", 1, "Diagram text", SourceExtractionStatus.Extracted) { ImageId = "img" }
        };
        // The production representation marks diagram blocks and their sources.
        var blocks = new DocumentBlock[] { new("n", DocumentContentKind.Paragraph, "Native text", null, "native", 0),
            new("o", DocumentContentKind.OcrText, "OCR text", null, "ocr", 0),
            new("d", DocumentContentKind.Diagram, "Diagram text", null, "diagram", 0) };
        // Use a diagram graph fixture from the real recognizer contract.
        sources[2] = sources[2] with { Diagram = new DiagramGraph([], []) };
        var full = Prepared(c) with { ExtractionMode = "ocr", DiagramRecognitionProfile = DiagramGraph.Profile,
            Chunking = new ChunkingOptions(), Submissions = [new(c.Id, "hash", "Native text\n\nOCR text\n\nDiagram text",
                ExtractionStatus.Partial, [], sources, [], Blocks: blocks)] };
        var (native, ocr) = EvidenceAblation.Derive(full);
        Assert.Equal("Native text", native.Submissions[0].Text);
        Assert.Equal("Native text\n\nOCR text", ocr.Submissions[0].Text);
        Assert.Equal(sources[..2], ocr.Submissions[0].Sources);
        Assert.Equal(blocks[..2], ocr.Submissions[0].Blocks);
        Assert.Equal(ExtractionStatus.Partial, native.Submissions[0].Status);
        Assert.Equal(full.ManifestSha256, ocr.ManifestSha256);
        Assert.All(ocr.Submissions[0].Chunks.SelectMany(x => x.Sources), s => Assert.NotEqual("diagram", s.SourceId));
        Assert.Throws<InvalidDataException>(() => EvidenceAblation.Derive(full with { Submissions =
            [full.Submissions[0] with { Blocks = null }] }));
    }

    [Fact]
    public async Task Preparation_freezes_text_and_chunk_source_offsets()
    {
        var dir = Directory.CreateTempSubdirectory("sgs-experiment-");
        try
        {
            string manifest = Path.Combine(dir.FullName, "dataset.json");
            var input = new BenchmarkDataset("test", "1", [Case("a")]);
            await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(input, BenchmarkJson.Options));
            var processor = new Mock<IDocumentProcessor>(MockBehavior.Strict);
            var prepared = await DatasetPreparer.PrepareAsync(manifest, processor.Object, "native", "eng");
            var submission = Assert.Single(prepared.Submissions);
            Assert.Equal("Processes are separate.", submission.Text);
            var chunk = Assert.Single(submission.Chunks);
            var span = Assert.Single(chunk.Sources);
            var source = Assert.Single(submission.Sources);
            Assert.Equal(source.Text.Substring(span.StartOffset, span.Length), chunk.Text);
            Assert.Equal(DatasetPreparer.Sha256(await File.ReadAllBytesAsync(manifest)), prepared.ManifestSha256);
            var roundtrip = JsonSerializer.Deserialize<PreparedDataset>(JsonSerializer.Serialize(prepared, BenchmarkJson.Options), BenchmarkJson.Options)!;
            Assert.Equal(submission.Text, Assert.Single(roundtrip.Submissions).Text);
            processor.VerifyNoOtherCalls();
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Preparation_freezes_configured_chunking_for_inline_answers()
    {
        var dir = Directory.CreateTempSubdirectory("sgs-experiment-chunking-");
        try
        {
            string manifest = Path.Combine(dir.FullName, "dataset.json");
            string answer = string.Join(" ", Enumerable.Repeat("isolation isolates processes", 15));
            await File.WriteAllTextAsync(manifest, JsonSerializer.Serialize(
                new BenchmarkDataset("test", "1", [Case("a") with { SubmissionText = answer }]), BenchmarkJson.Options));
            var processor = new Mock<IDocumentProcessor>(MockBehavior.Strict);
            var chunking = new ChunkingOptions { MaxEstimatedTokens = 16, OverlapEstimatedTokens = 2 };
            var prepared = await DatasetPreparer.PrepareAsync(manifest, processor.Object, "ocr", "eng",
                chunking: chunking, ocrPageSegmentationMode: 6, ocrImageScaleFactor: 2,
                ocrConvertToGrayscale: false, ocrFallbackToSparseText: true,
                diagramRecognitionProfile: DiagramGraph.Profile);

            Assert.Equal(chunking, prepared.Chunking);
            Assert.Equal(6, prepared.OcrPageSegmentationMode);
            Assert.Equal(2, prepared.OcrImageScaleFactor);
            Assert.False(prepared.OcrConvertToGrayscale);
            var restored = JsonSerializer.Deserialize<PreparedDataset>(JsonSerializer.Serialize(prepared,
                BenchmarkJson.Options), BenchmarkJson.Options);
            Assert.Equal(2, restored!.OcrImageScaleFactor);
            Assert.False(restored.OcrConvertToGrayscale);
            Assert.True(restored.OcrFallbackToSparseText);
            Assert.Equal(DiagramGraph.Profile, restored.DiagramRecognitionProfile);
            Assert.True(Assert.Single(prepared.Submissions).Chunks.Count > 1);
            Assert.Equal(answer, Assert.Single(prepared.Submissions).Text);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task Repetitions_record_failures_and_normalize_error_without_mixing_reference_kinds()
    {
        var data = Prepared(Case("a"), Case("b", 100, 50), Case("c", 10, 10, ReferenceKind.Synthetic),
            Case("d", 10, null, ReferenceKind.Unlabeled));
        int calls = 0;
        var runner = new ExperimentRunner((request, _) =>
        {
            Assert.Equal(GradingStrategies.PageEvidence, request.Pipeline);
            Assert.Equal("Processes are separate.", request.DocumentText);
            Assert.Single(request.Criteria);
            int n = calls++;
            if (n == 5)
            {
                throw new RpcException(new Status(StatusCode.Unavailable, "private detail"));
            }

            return Task.FromResult(Response(request, n == 4 ? .4 : .6));
        });
        var attempts = new List<EvaluationAttempt>();
        for (int repetition = 1; repetition <= 2; repetition++)
            for (int i = 0; i < data.Submissions.Count; i++)
                attempts.Add(await runner.EvaluatePageInputAsync(data.Dataset.Cases[i], data.Submissions[i], Input(data.Submissions[i]), repetition));

        Assert.Equal(8, attempts.Count);
        Assert.Equal(AttemptStatus.RpcFailure, attempts[5].Status);
        Assert.Null(attempts[5].Score);
        Assert.Equal("Unavailable", attempts[5].Failure);
        var metrics = ExperimentMetrics.Calculate(attempts);
        var teacher = metrics.Single(m => m.ReferenceKind == ReferenceKind.Teacher && m.WorkType is null);
        Assert.Equal(3, teacher.Scored);
        Assert.Equal(10, teacher.Mae!.Value, 8);
        Assert.Equal(10, teacher.Rmse!.Value, 8);
        Assert.Equal(1, teacher.Within10Points);
        Assert.Equal(0.25, teacher.FailureRate);
        Assert.Equal(1, teacher.ReviewRate);
        Assert.Equal(0, teacher.AutomaticCoverage);
        Assert.Equal(20, teacher.MeanRepeatedScoreRange!.Value, 8);
        Assert.Null(metrics.Single(m => m.ReferenceKind == ReferenceKind.Unlabeled && m.WorkType is null).Mae);
        Assert.Equal(40, metrics.Single(m => m.ReferenceKind == ReferenceKind.Synthetic && m.WorkType is null).Mae!.Value, 8);
    }

    [Fact]
    public async Task Unreadable_and_missing_scores_are_not_zero_grades()
    {
        var data = Prepared(Case("a"), Case("b"));
        data = data with { Submissions = [data.Submissions[0] with { Status = ExtractionStatus.Unreadable }, data.Submissions[1]] };
        int calls = 0;
        var runner = new ExperimentRunner((_, _) =>
        {
            calls++;
            return Task.FromResult(new EvaluateDocumentResponse { MaxScore = 10, RiskIndicator = 1 });
        });
        var attempts = new List<EvaluationAttempt>();
        for (int i = 0; i < data.Submissions.Count; i++)
            attempts.Add(await runner.EvaluatePageInputAsync(data.Dataset.Cases[i], data.Submissions[i], Input(data.Submissions[i]), 1));

        Assert.Equal(1, calls);
        Assert.Equal(AttemptStatus.ExtractionUnavailable, attempts[0].Status);
        Assert.Equal(AttemptStatus.NoScore, attempts[1].Status);
        Assert.All(attempts, a => { Assert.Null(a.Score); Assert.True(a.RequiresReview); });
        Assert.Null(ExperimentMetrics.Calculate(attempts)[0].Mae);
    }

    [Fact]
    public void Rejects_invalid_reference_grade_and_duplicate_case_ids()
    {
        Assert.Throws<InvalidDataException>(() => DatasetPreparer.Validate(Prepared(Case("a", reference: 11)).Dataset));
        Assert.Throws<InvalidDataException>(() => DatasetPreparer.Validate(Prepared(Case("a"), Case("a")).Dataset));
        Assert.Throws<InvalidDataException>(() => DatasetPreparer.Validate(Prepared(Case("a", kind: ReferenceKind.Unlabeled)).Dataset));
    }
}
