using SemanticAnalysis.Service.Protos;
using SGS.SemanticAnalysis.Client;

namespace SGS.ServicesTests.Mappings;

public sealed class AtomicGradingRequestBuilderTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    public void Shared_builder_preserves_atomic_request_contract(bool partial, bool verify, bool compact)
    {
        var rubric = new AtomicRubricInput { AssignmentId = "assignment", Version = "v1", MaxScore = 100 };
        var expected = new AtomicDocumentRequest
        {
            Question = "Question", DocumentText = "Context", Rubric = rubric,
            PartialExtraction = partial, Verify = verify, CompactVerificationContext = compact,
            ExpectedModel = "model", ExpectedProvider = "provider", ExpectedMaxTokens = 8192
        };

        var request = AtomicGradingRequestBuilder.Create("Question", "Context", rubric, partial,
            "model", "provider", 8192, verify, compact);

        Assert.Equal(expected, request);
        Assert.False(request.HasCriterionReviewBudget);
        Assert.NotSame(rubric, request.Rubric);
        rubric.Version = "changed";
        Assert.Equal("v1", request.Rubric.Version);
    }

    [Fact]
    public void Missing_route_or_document_cannot_create_a_request()
    {
        var rubric = new AtomicRubricInput();
        Assert.Throws<ArgumentException>(() => AtomicGradingRequestBuilder.Create("Question", " ", rubric, false, "model", "provider", 8192));
        Assert.Throws<ArgumentException>(() => AtomicGradingRequestBuilder.Create("Question", "Context", rubric, false, "model", "", 8192));
        Assert.Throws<ArgumentOutOfRangeException>(() => AtomicGradingRequestBuilder.Create("Question", "Context", rubric, false, "model", "provider", 0));
    }
}
