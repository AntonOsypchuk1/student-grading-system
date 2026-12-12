using Google.Protobuf;
using SemanticAnalysis.Service.Protos;
using SGS.Experiments.Models;
using SGS.Experiments.Mappings;

namespace SGS.ServicesTests.Mappings;

public sealed class BenchmarkRequestMappingTests
{
    [Fact]
    public void Text_request_preserves_the_previous_wire_payload()
    {
        var source = Case();
        var actual = source.ToGrpcRequest("selected context", "llm-only-v1", true);
        var expected = new EvaluateDocumentRequest
        {
            DocumentText = "selected context",
            Question = "Explain isolation.",
            MaxScore = 10,
            Pipeline = "llm-only-v1",
            PartialExtraction = true,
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
        var source = Case();
        var bytes = ByteString.CopyFrom(new byte[] { 1, 2, 3 });
        var native = new PageComparisonInput("native", "", bytes, 3);
        var text = new PageComparisonInput("text", "page text", ByteString.Empty, 3);

        var pdfRequest = source.ToGrpcRequest(native.Text, "page-evidence-v1", false, native);
        var textRequest = source.ToGrpcRequest(text.Text, "page-evidence-v1", true, text);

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
        var changed = source with
        {
            Id = "different-case",
            Reference = new(ReferenceKind.Teacher, 9, "private teacher note"),
            SubmissionText = "different original submission"
        };

        var first = source.ToGrpcRequest("same context", "llm-only-v1", false);
        var second = changed.ToGrpcRequest("same context", "llm-only-v1", false);

        Assert.Equal(first.ToByteArray(), second.ToByteArray());
    }

    private static BenchmarkCase Case() => new("case-1", WorkType.Theoretical, "Explain isolation.", 10,
        [
            new("a", "Mechanism", 4, 0.4, [new("c1", ["one", "two"], true)]),
            new("b", "Limitations", 6, 0.6, [new("c2", ["three"])])
        ],
        new(ReferenceKind.Teacher, 5, "private reference"), SubmissionText: "original submission");
}
