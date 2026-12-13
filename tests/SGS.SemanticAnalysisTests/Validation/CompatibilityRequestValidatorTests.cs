using FluentValidation;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Protos;
using SemanticAnalysis.Service.Validation;
using GrpcService = SemanticAnalysis.Service.Protos.SemanticAnalysisService;

namespace SGS.SemanticAnalysisTests.Validation;

public sealed class CompatibilityRequestValidatorTests
{
    [Fact]
    public void Registration_DiscoversBothValidators()
    {
        var services = new ServiceCollection();
        services.AddSemanticValidation();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        Assert.IsType<EvaluateCriteriaRequestValidator>(
            Assert.Single(scope.ServiceProvider.GetServices<IValidator<EvaluateCriteriaRequest>>()));
        Assert.IsType<GenerateSummaryRequestValidator>(
            Assert.Single(scope.ServiceProvider.GetServices<IValidator<GenerateSummaryRequest>>()));
    }

    [Fact]
    public void Criteria_CollectsErrorsAcrossDocumentAndItems()
    {
        var request = new EvaluateCriteriaRequest
        {
            DocumentText = " ",
            Criteria = { new CriterionInfoRequest(), new CriterionInfoRequest() }
        };
        var result = new EvaluateCriteriaRequestValidator().Validate(request);

        Assert.Contains(result.Errors, e => e.PropertyName == "DocumentText");
        Assert.Contains(result.Errors, e => e.PropertyName == "Criteria");
        Assert.Contains(result.Errors, e => e.PropertyName == "Criteria[0]");
        Assert.Contains(result.Errors, e => e.PropertyName == "Criteria[1]");
    }

    [Fact]
    public void Criteria_DoesNotAddTitleWeightOrScaleRestrictions()
    {
        var request = new EvaluateCriteriaRequest
        {
            DocumentText = "answer",
            Criteria = { new CriterionInfoRequest { Id = "a", Description = "criterion" } }
        };

        Assert.True(new EvaluateCriteriaRequestValidator().Validate(request).IsValid);
    }

    [Theory]
    [InlineData(0, 10, true)]
    [InlineData(10, 10, true)]
    [InlineData(-1, 10, false)]
    [InlineData(11, 10, false)]
    [InlineData(0, 0, false)]
    [InlineData(double.NaN, 10, false)]
    [InlineData(1, double.PositiveInfinity, false)]
    public void Summary_PreservesScoreBoundaries(double score, double maxScore, bool valid)
    {
        var request = new GenerateSummaryRequest { EvaluationResult = "result", Score = score, MaxScore = maxScore };
        Assert.Equal(valid, new GenerateSummaryRequestValidator().Validate(request).IsValid);
    }

    [Fact]
    public async Task InvalidCompatibilityRequests_PreserveGrpcStatusAndDetail()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Auth:ApiKey", "test-only-key"));
        using var channel = GrpcChannel.ForAddress("http://localhost",
            new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var client = new GrpcService.SemanticAnalysisServiceClient(channel);
        var headers = new Metadata { { "x-api-key", "test-only-key" } };

        var criteriaError = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.EvaluateCriteriaAsync(new EvaluateCriteriaRequest(), headers));
        Assert.Equal(StatusCode.InvalidArgument, criteriaError.StatusCode);
        Assert.Equal("Document and unique rubric criteria are required.", criteriaError.Status.Detail);

        var summaryError = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.GenerateSummaryAsync(new GenerateSummaryRequest(), headers));
        Assert.Equal(StatusCode.InvalidArgument, summaryError.StatusCode);
        Assert.Equal("Summary input needs valid evaluation results and score/scale.", summaryError.Status.Detail);
    }
}
