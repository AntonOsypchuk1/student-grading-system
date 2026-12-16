using FluentValidation;
using FluentValidation.Results;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Validation;
using SGS.Grading;
using Proto = SemanticAnalysis.Service.Protos;

namespace SGS.SemanticAnalysisTests.Validation;

public sealed class EvaluationRequestValidatorTests
{
    private readonly EvaluationRequestValidator _validator = new(TestEvaluationSettings.Default);

    [Fact]
    public void Registration_DiscoversEvaluationValidator()
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddSemanticValidation();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.IsType<EvaluationRequestValidator>(
            Assert.Single(scope.ServiceProvider.GetServices<IValidator<EvaluationValidationInput>>()));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Concepts_AreRequiredOnlyWhenSelectedPipelineUsesLexicalEvidence(bool requireConcepts, bool expected)
    {
        var request = EvaluationTests.Request();
        request = request with { Criteria = [request.Criteria[0] with { Concepts = [] }] };
        Assert.Equal(expected, Validate(request, requireConcepts).IsValid);
    }

    [Fact]
    public void InvalidConceptsAreRejectedEvenWhenOptional()
    {
        var request = EvaluationTests.Request();
        request = request with { Criteria = [request.Criteria[0] with { Concepts = [new("x", [" "])] }] };
        Assert.False(Validate(request, false).IsValid);
    }

    [Fact]
    public void ValidPageTextAndNativePdfRemainSupported()
    {
        var text = EvaluationTests.Request() with { Pipeline = GradingStrategies.PageEvidence, PageCount = 1 };
        Assert.True(Validate(text, false).IsValid);
        var pdf = text with { DocumentText = "", PdfContent = "%PDF-1.7"u8.ToArray() };
        Assert.True(Validate(pdf, false).IsValid);
        Assert.True(Validate(text with { PartialExtraction = true }, false).IsValid);
    }

    [Fact]
    public void PageInput_PreservesMutualExclusionAndStrategyRestrictions()
    {
        var request = EvaluationTests.Request() with { Pipeline = GradingStrategies.PageEvidence, PageCount = 1 };
        var pdf = "%PDF-1.7"u8.ToArray();
        const string exclusive = "Supply exactly one PDF or page-tagged text and a positive page count.";
        Assert.Equal(exclusive, Validate(request with { PdfContent = pdf }, false).Errors[0].ErrorMessage);
        Assert.Equal(exclusive, Validate(request with { DocumentText = "" }, false).Errors[0].ErrorMessage);
        Assert.Equal(exclusive, Validate(request with { PageCount = 0 }, false).Errors[0].ErrorMessage);
        Assert.Equal("Page input is only supported by the page-evidence strategy.",
            Validate(request with { Pipeline = "llm-only-v1" }, false).Errors[0].ErrorMessage);
    }

    [Fact]
    public void NativePdf_PreservesSignatureSizeAndPartialExtractionChecks()
    {
        var request = EvaluationTests.Request() with
        {
            Pipeline = GradingStrategies.PageEvidence, PageCount = 1, DocumentText = "",
            PdfContent = "%PDF-1.7"u8.ToArray()
        };
        byte[] tooLarge = new byte[PageInputContract.MaxPdfBytes + 1];
        "%PDF-"u8.CopyTo(tooLarge);
        const string error = "Invalid native PDF input or extraction status.";
        Assert.Equal(error, Validate(request with { PdfContent = tooLarge }, false).Errors[0].ErrorMessage);
        Assert.Equal(error, Validate(request with { PdfContent = "not pdf"u8.ToArray() }, false).Errors[0].ErrorMessage);
        Assert.Equal(error, Validate(request with { PartialExtraction = true }, false).Errors[0].ErrorMessage);
    }

    [Theory]
    [InlineData(100_000, 10_000, true)]
    [InlineData(100_001, 10_000, false)]
    [InlineData(100_000, 10_001, false)]
    public void TextLimits_PreserveInclusiveBoundaries(int textLength, int questionLength, bool expected)
    {
        var request = EvaluationTests.Request(new string('x', textLength)) with
        {
            Question = new string('q', questionLength)
        };
        Assert.Equal(expected, Validate(request).IsValid);
    }

    [Fact]
    public void TotalWeightMustRemainFinite()
    {
        var request = EvaluationTests.Request();
        var criterion = request.Criteria[0] with { Weight = double.MaxValue };
        request = request with { Criteria = [criterion, criterion with { Id = "second" }] };
        Assert.Equal("Total criterion weight is too large.", Assert.Single(Validate(request).Errors).ErrorMessage);
    }

    [Fact]
    public void IndependentErrorsAreCollectedAcrossCriteriaAndFields()
    {
        var request = EvaluationTests.Request();
        request = request with
        {
            DocumentText = "", MaxScore = 0,
            Criteria = [request.Criteria[0] with { Weight = 0 },
                request.Criteria[0] with { Id = "second", Concepts = [] }]
        };
        var errors = Validate(request).Errors;
        Assert.Equal(5, errors.Count);
        Assert.Equal("Supply exactly one PDF or page-tagged text and a positive page count.", errors[0].ErrorMessage);
        Assert.Contains(errors, error => error.PropertyName.EndsWith("Criteria[0]", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.PropertyName.EndsWith("Criteria[1]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InvalidGrpcInput_PreservesFirstErrorDetail()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Auth:ApiKey", "test-only-key"));
        using var channel = GrpcChannel.ForAddress("http://localhost",
            new GrpcChannelOptions { HttpHandler = factory.Server.CreateHandler() });
        var client = new Proto.SemanticAnalysisService.SemanticAnalysisServiceClient(channel);
        var headers = new Metadata { { "x-api-key", "test-only-key" } };
        var error = await Assert.ThrowsAsync<RpcException>(async () =>
            await client.EvaluateDocumentAsync(new Proto.EvaluateDocumentRequest
            {
                MaxScore = 0, Pipeline = GradingStrategies.PageEvidence
            }, headers));
        Assert.Equal(StatusCode.InvalidArgument, error.StatusCode);
        Assert.Equal("Supply exactly one PDF or page-tagged text and a positive page count.", error.Status.Detail);
    }

    private ValidationResult Validate(EvaluationRequest request, bool requireConcepts = true) =>
        _validator.Validate(new EvaluationValidationInput(request, requireConcepts));
}
