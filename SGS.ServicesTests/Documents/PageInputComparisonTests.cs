using Google.Protobuf;
using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Models;
using SGS.Experiments.Comparisons;
using SGS.Experiments.Execution;
using SGS.Experiments.Models;
using SGS.Grading;

namespace SGS.ServicesTests.Documents;

public sealed class PageInputComparisonTests
{
    private static PreparedCase Submission()
    {
        var native = new DocumentSource("page", 1, "Title", SourceExtractionStatus.Extracted);
        var ocr = new DocumentSource("ocr", 2, "Neighbor FULL", SourceExtractionStatus.Extracted);
        var blocks = new[]
        {
            new DocumentBlock("b1", DocumentContentKind.Heading, native.Text, null, native.SourceId, 0),
            new DocumentBlock("b2", DocumentContentKind.OcrText, ocr.Text, null, ocr.SourceId, 0)
        };
        return new("case", "hash", string.Join("\n\n", blocks.Select(b => b.Text)), ExtractionStatus.Partial,
            [], [native, ocr], [], Blocks: blocks);
    }

    [Fact]
    public void Full_text_preserves_real_block_order_and_page_numbers()
    {
        var input = PageInputComparison.BuildTextInput(Submission(), 2);
        Assert.Null(input.Failure);
        Assert.Equal("[PDF page 1]\n\nTitle\n\n[PDF page 2]\n\nNeighbor FULL", input.Text);
        Assert.True(input.Pdf.IsEmpty);
    }

    [Fact]
    public void Corrupted_source_span_is_not_sent_to_model()
    {
        var input = PageInputComparison.BuildTextInput(Submission() with { Text = "changed" }, 2);
        Assert.NotNull(input.Failure);
        Assert.Empty(input.Text);
    }

    [Fact]
    public async Task Native_arm_does_not_depend_on_successful_sgs_extraction()
    {
        var c = new BenchmarkCase("case", WorkType.Laboratory, "Configure OSPF", 100,
            [new("task", "Verify OSPF", 10, 1, [])], new(ReferenceKind.Synthetic, 80, "Test fixture."), SubmissionText: "Fixture");
        var sub = Submission() with { Text = "", Status = ExtractionStatus.Unreadable };
        int calls = 0;
        var runner = new ExperimentRunner((request, _) =>
        {
            calls++;
            Assert.Equal(GradingStrategies.PageEvidence, request.Pipeline);
            Assert.True(request.PdfContent.Length > 0);
            Assert.Empty(request.DocumentText);
            Assert.False(request.PartialExtraction);
            Assert.Equal(2, request.PageCount);
            return Task.FromResult(new EvaluateDocumentResponse
            {
                Score = 80, MaxScore = 100, RiskIndicator = 0.3, RequiresTeacherReview = true, MethodVersion = GradingStrategies.PageEvidence,
                ModelCall = new ModelCallDiagnostics { TransportComparable = true, Requests = 1, Model = PageInputContract.Model, Provider = "OpenAI" },
                Criteria = { new HybridCriterionResult { Id = "task", NormalizedScore = 0.8, Evidence = { new GradingEvidence
                    { Source = GradingStrategies.PageSource, NormalizedScore = 0.8, PageObservations = { new PageObservation { Page = 2, Observation = "Neighbor FULL" } } } } } }
            });
        });
        var text = await runner.EvaluatePageInputAsync(c, sub, PageInputComparison.BuildTextInput(sub, 2), 1);
        var native = await runner.EvaluatePageInputAsync(c, sub,
            new(PageInputContract.NativePdf, "", ByteString.CopyFromUtf8("%PDF-1.4\nfixture"), 2), 1);
        Assert.Equal(AttemptStatus.ExtractionUnavailable, text.Status);
        Assert.Equal(AttemptStatus.Scored, native.Status);
        Assert.Equal(80d, native.Score!.Value, 8);
        Assert.Equal(1, calls);
    }
}
