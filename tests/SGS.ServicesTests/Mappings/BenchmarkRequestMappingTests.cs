using Google.Protobuf;
using SemanticAnalysis.Service.Protos;
using SGS.Experiments.Models;
using SGS.Experiments.Mappings;
using SGS.Grading;

namespace SGS.ServicesTests.Mappings;

public sealed class BenchmarkRequestMappingTests
{
    [Fact]
    public void Page_text_request_preserves_wire_payload()
    {
        var source = Case();
        var actual = source.ToGrpcRequest(new PageComparisonInput("text", "selected context", ByteString.Empty, 3), true);
        var expected = new EvaluateDocumentRequest
        {
            DocumentText = "selected context", Question = "Explain isolation.", MaxScore = 10,
            Pipeline = GradingStrategies.PageEvidence, PartialExtraction = true, PageCount = 3,
            Criteria =
            {
                new EvaluationCriterion
                {
                    Id = "a", Description = "Mechanism", MaxScore = 4, Weight = 0.4,
                    Concepts = { new ExpectedConcept { Id = "c1", Required = true, Alternatives = { "one", "two" } } }
                },
                new EvaluationCriterion
                {
                    Id = "b", Description = "Limitations", MaxScore = 6, Weight = 0.6,
                    Concepts = { new ExpectedConcept { Id = "c2", Alternatives = { "three" } } }
                }
            }
        };
        Assert.True(actual.HasMaxScore);
        Assert.Equal(expected.ToByteArray(), actual.ToByteArray());
    }

    [Fact]
    public void Page_request_preserves_pdf_bytes_and_page_count()
    {
        var bytes = ByteString.CopyFrom(new byte[] { 1, 2, 3 });
        var pdfRequest = Case().ToGrpcRequest(new PageComparisonInput("native", "", bytes, 3), false);
        var textRequest = Case().ToGrpcRequest(new PageComparisonInput("text", "page text", ByteString.Empty, 3), true);
        Assert.Equal(bytes, pdfRequest.PdfContent);
        Assert.Equal(3, pdfRequest.PageCount);
        Assert.Empty(pdfRequest.DocumentText);
        Assert.False(pdfRequest.PartialExtraction);
        Assert.True(textRequest.PdfContent.IsEmpty);
        Assert.Equal(3, textRequest.PageCount);
        Assert.Equal("page text", textRequest.DocumentText);
        Assert.True(textRequest.PartialExtraction);
    }

    [Fact]
    public void Reference_grades_and_provenance_do_not_change_the_wire_payload()
    {
        var source = Case();
        var changed = source with { Id = "different-case",
            Reference = new(ReferenceKind.Teacher, 9, "private teacher note"), SubmissionText = "different original submission" };
        var input = new PageComparisonInput("text", "same context", ByteString.Empty, 1);
        Assert.Equal(source.ToGrpcRequest(input, false).ToByteArray(), changed.ToGrpcRequest(input, false).ToByteArray());
    }

    private static BenchmarkCase Case() => new("case-1", WorkType.Theoretical, "Explain isolation.", 10,
        [new("a", "Mechanism", 4, 0.4, [new("c1", ["one", "two"], true)]),
         new("b", "Limitations", 6, 0.6, [new("c2", ["three"])])],
        new(ReferenceKind.Teacher, 5, "private reference"), SubmissionText: "original submission");
}
