using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Evaluation;
using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Pipelines;
using SemanticAnalysis.Service.Validation;
using SGS.Grading;

namespace SGS.SemanticAnalysisTests;

public sealed class EvaluationPipelineRegressionTests
{
    [Fact]
    public async Task ProviderFailuresPreserveExecutionAndFailureOrder()
    {
        var calls = new List<string>();
        var pipeline = Pipeline(GradingStrategies.AgreementHybrid,
            new TestProvider(GradingStrategies.LexicalSource, (_, _) =>
            {
                calls.Add(GradingStrategies.LexicalSource);
                throw new InvalidDataException("invalid evidence");
            }),
            new TestProvider(GradingStrategies.LlmSource, (_, _) =>
            {
                calls.Add(GradingStrategies.LlmSource);
                throw new HttpRequestException("unavailable", null, HttpStatusCode.TooManyRequests);
            }));

        var result = await pipeline.EvaluateAsync(EvaluationTests.Request());

        Assert.Equal(new[] { GradingStrategies.LexicalSource, GradingStrategies.LlmSource }, calls);
        Assert.Null(result.Score);
        Assert.Empty(result.Criteria);
        Assert.Equal(1d, result.Risk.Indicator);
        Assert.True(result.Risk.RequiresTeacherReview);
        Assert.Equal(new[]
        {
            $"provider_failed:{GradingStrategies.LexicalSource}",
            $"provider_reason:{GradingStrategies.LexicalSource}:invalid_evidence",
            $"provider_failed:{GradingStrategies.LlmSource}",
            $"provider_reason:{GradingStrategies.LlmSource}:http_429",
            $"required_evidence_unavailable:{GradingStrategies.LlmSource}",
            $"required_evidence_unavailable:{GradingStrategies.LexicalSource}"
        }, result.Risk.Factors);
    }

    [Fact]
    public async Task LegacyPipelineDoesNotExposeDetailedProviderFailureReasons()
    {
        var pipeline = Pipeline(GradingStrategies.LegacyHybrid,
            new TestProvider(GradingStrategies.LlmSource, (_, _) => throw new InvalidDataException("invalid")),
            new TestProvider(GradingStrategies.LexicalSource, (request, _) =>
                Task.FromResult(Batch(request, GradingStrategies.LexicalSource, 1))));

        var result = await pipeline.EvaluateAsync(EvaluationTests.Request());

        Assert.Null(result.Score);
        Assert.Equal(new[]
        {
            $"provider_failed:{GradingStrategies.LlmSource}",
            $"required_evidence_unavailable:{GradingStrategies.LlmSource}"
        }, result.Risk.Factors);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public async Task InvalidNormalizedEvidenceIsRejectedBeforeFusion(double score)
    {
        var pipeline = Pipeline(GradingStrategies.LlmOnly,
            new TestProvider(GradingStrategies.LlmSource, (request, _) =>
                Task.FromResult(Batch(request, GradingStrategies.LlmSource, score))));

        var result = await pipeline.EvaluateAsync(EvaluationTests.Request());

        Assert.Null(result.Score);
        Assert.Equal(new[]
        {
            $"provider_failed:{GradingStrategies.LlmSource}",
            $"provider_reason:{GradingStrategies.LlmSource}:invalid_evidence",
            $"required_evidence_unavailable:{GradingStrategies.LlmSource}"
        }, result.Risk.Factors);
    }

    [Fact]
    public async Task DuplicateSuccessfulProvidersDoNotProduceGrade()
    {
        var provider = new TestProvider(GradingStrategies.LlmSource, (request, _) =>
            Task.FromResult(Batch(request, GradingStrategies.LlmSource, 1)));
        var pipeline = Pipeline(GradingStrategies.LlmOnly, provider, provider);

        var result = await pipeline.EvaluateAsync(EvaluationTests.Request());

        Assert.Null(result.Score);
        Assert.Equal($"required_evidence_unavailable:{GradingStrategies.LlmSource}",
            Assert.Single(result.Risk.Factors));
    }

    [Fact]
    public async Task CancellationStopsSubsequentProviders()
    {
        using var cancellation = new CancellationTokenSource();
        bool secondCalled = false;
        var pipeline = Pipeline(GradingStrategies.AgreementHybrid,
            new TestProvider(GradingStrategies.LlmSource, (_, token) =>
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("Expected cancellation.");
            }),
            new TestProvider(GradingStrategies.LexicalSource, (request, _) =>
            {
                secondCalled = true;
                return Task.FromResult(Batch(request, GradingStrategies.LexicalSource, 1));
            }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            pipeline.EvaluateAsync(EvaluationTests.Request(), cancellation.Token));
        Assert.False(secondCalled);
    }

    private static OpenAnswerEvaluationPipeline Pipeline(string method, params IGradingEvidenceProvider[] providers) =>
        new(providers, new ComparativeGradeFusion(method), new HeuristicRiskEstimator(),
            NullLogger<OpenAnswerEvaluationPipeline>.Instance,
            new EvaluationRequestValidator(TestEvaluationSettings.Default), method);

    private static EvidenceBatch Batch(EvaluationRequest request, string source, double score) =>
        new(source, request.Criteria.Select(criterion =>
            new global::SemanticAnalysis.Service.Evaluation.Models.Evidence(criterion.Id, source, score, [], [], "Fixture evidence.")).ToArray());

    private sealed class TestProvider(string source,
        Func<EvaluationRequest, CancellationToken, Task<EvidenceBatch>> collect) : IGradingEvidenceProvider
    {
        public string Source => source;

        public Task<EvidenceBatch> CollectAsync(EvaluationRequest request, CancellationToken cancellationToken) =>
            collect(request, cancellationToken);
    }
}
