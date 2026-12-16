using Grpc.Core;
using Moq;
using SGS.Application.Mappings;
using SGS.SemanticAnalysis.Client;
using Contracts = SemanticAnalysis.Service.Protos;
using DomainRequests = SGS.Domain.Structures.PromptRequests;

namespace SGS.ServicesTests.Analysis;

public sealed class SemanticAnalysisClientTests
{
    [Fact]
    public async Task Compatibility_calls_preserve_academic_mapping_and_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var grpc = new Mock<Contracts.SemanticAnalysisService.SemanticAnalysisServiceClient>(MockBehavior.Strict);
        grpc.Setup(c => c.EvaluateCriteriaAsync(
                It.Is<Contracts.EvaluateCriteriaRequest>(r => r.DocumentText == "submission"),
                It.IsAny<Metadata>(), It.IsAny<DateTime?>(), token))
            .Returns(Call(new Contracts.EvaluateCriteriaResponse
            {
                CriteriaResults = { new Contracts.CriterionResultResponse { Id = "a", Score = 42 } }
            }));
        grpc.Setup(c => c.GenerateSummaryAsync(
                It.Is<Contracts.GenerateSummaryRequest>(r => r.Score == 42 && r.MaxScore == 100),
                It.IsAny<Metadata>(), It.IsAny<DateTime?>(), token))
            .Returns(Call(new Contracts.GenerateSummaryResponse { Summary = "summary" }));
        ISemanticAnalysisClient client = new SemanticAnalysisClient(grpc.Object);

        var criteria = (await client.EvaluateCriteriaAsync(
            new DomainRequests.EvaluateCriteriaRequest { DocumentText = "submission" }.ToGrpc(), token)).ToDomain();
        var summary = (await client.GenerateSummaryAsync(
            new DomainRequests.GenerateSummaryRequest { EvaluationResult = "details", Score = 42 }.ToGrpc(), token)).ToDomain();

        Assert.Equal(42d, Assert.Single(criteria.CriteriaResults).Score);
        Assert.Equal("summary", summary.Summary);
        grpc.VerifyAll();
    }

    [Fact]
    public async Task Evaluation_calls_forward_requests_and_preserve_absent_scores()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        var document = new Contracts.EvaluateDocumentRequest { DocumentText = "evidence" };
        var atomic = new Contracts.AtomicDocumentRequest { DocumentText = "evidence", Verify = true };
        var documentResponse = new Contracts.EvaluateDocumentResponse { RequiresTeacherReview = true };
        var atomicResponse = new Contracts.AtomicDocumentResponse
        {
            Initial = new Contracts.AtomicPassResult { RequiresTeacherReview = true }
        };
        var grpc = new Mock<Contracts.SemanticAnalysisService.SemanticAnalysisServiceClient>(MockBehavior.Strict);
        grpc.Setup(c => c.EvaluateDocumentAsync(document, It.IsAny<Metadata>(), It.IsAny<DateTime?>(), token))
            .Returns(Call(documentResponse));
        grpc.Setup(c => c.EvaluateAtomicDocumentAsync(atomic, It.IsAny<Metadata>(), It.IsAny<DateTime?>(), token))
            .Returns(Call(atomicResponse));
        ISemanticAnalysisClient client = new SemanticAnalysisClient(grpc.Object);

        var evaluated = await client.EvaluateDocumentAsync(document, token);
        var verified = await client.EvaluateAtomicDocumentAsync(atomic, token);
        Assert.Same(documentResponse, evaluated);
        Assert.Same(atomicResponse, verified);
        Assert.False(evaluated.HasScore);
        Assert.False(verified.Initial.HasCandidateScore);
        Assert.True(verified.Initial.RequiresTeacherReview);
        grpc.VerifyAll();
    }

    [Fact]
    public void Client_has_no_dependency_on_academic_or_semantic_host_assemblies()
    {
        var references = typeof(ISemanticAnalysisClient).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(references, reference =>
            reference.Name?.StartsWith("SGS.Academic.", StringComparison.Ordinal) == true ||
            reference.Name is "SGS.SemanticAnalysis.Service" or "SGS.SemanticAnalysis.Core");
        Assert.Contains(references, reference => reference.Name == "SGS.SemanticAnalysis.Contracts");
    }

    private static AsyncUnaryCall<T> Call<T>(T response) => new(
        Task.FromResult(response), Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => new Metadata(), () => { });
}
