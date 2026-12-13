using FluentValidation;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Settings;
using SemanticAnalysis.Service.Validation;
using SGS.Evidence;

namespace SGS.SemanticAnalysisTests.Validation;

public sealed class EvaluationInputSettingsTests
{
    [Fact]
    public void ConfiguredLimits_AreBoundAndUsedByBothRegisteredValidators()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Auth:ApiKey", "test-only-key");
            builder.UseSetting("EvaluationInputSettings:MaxQuestionCharacters", "3");
            builder.UseSetting("EvaluationInputSettings:MaxDocumentCharacters", "4");
            builder.UseSetting("EvaluationInputSettings:MaxCriteria", "1");
            builder.UseSetting("EvaluationInputSettings:MaxAtomicItems", "1");
        });
        using var scope = factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IOptions<EvaluationInputSettings>>().Value;
        Assert.Equal(3, settings.MaxQuestionCharacters);
        Assert.Equal(4, settings.MaxDocumentCharacters);
        Assert.Equal(1, settings.MaxCriteria);
        Assert.Equal(1, settings.MaxAtomicItems);

        var validator = scope.ServiceProvider.GetRequiredService<IValidator<EvaluationValidationInput>>();
        var request = EvaluationTests.Request("abcd") with { Question = "abc" };
        Assert.True(validator.Validate(new EvaluationValidationInput(request, true)).IsValid);
        Assert.False(validator.Validate(new EvaluationValidationInput(request with { Question = "abcd" }, true)).IsValid);
        Assert.False(validator.Validate(new EvaluationValidationInput(request with { DocumentText = "abcde" }, true)).IsValid);
        var twoCriteria = request with { Criteria = [request.Criteria[0], request.Criteria[0] with { Id = "second" }] };
        Assert.Equal("Provide 1–1 criteria with unique IDs.",
            Assert.Single(validator.Validate(new EvaluationValidationInput(twoCriteria, true)).Errors).ErrorMessage);

        var atomic = scope.ServiceProvider.GetRequiredService<IValidator<AtomicEvaluationValidationInput>>();
        Assert.True(atomic.Validate(new AtomicEvaluationValidationInput("abc", "abcd", Rubric(1, 1))).IsValid);
        Assert.False(atomic.Validate(new AtomicEvaluationValidationInput("abcd", "abcd", Rubric(1, 1))).IsValid);
        Assert.False(atomic.Validate(new AtomicEvaluationValidationInput("abc", "abcde", Rubric(1, 1))).IsValid);
        Assert.False(atomic.Validate(new AtomicEvaluationValidationInput("abc", "abcd", Rubric(2, 1))).IsValid);
        Assert.False(atomic.Validate(new AtomicEvaluationValidationInput("abc", "abcd", Rubric(1, 2))).IsValid);
    }

    [Fact]
    public async Task ConfiguredTextLimits_AreAlsoEnforcedByDirectModelCallGuards()
    {
        var options = Options.Create(new EvaluationInputSettings
        {
            MaxQuestionCharacters = 3,
            MaxDocumentCharacters = 4
        });
        var runner = new NoModelCallsRunner();
        var rubric = Rubric(1, 1);
        var provider = new AtomicEvidenceProvider(runner, options);
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CollectAsync("abcd", "abcd", rubric));
        await Assert.ThrowsAsync<ArgumentException>(() => provider.CollectAsync("abc", "abcde", rubric));

        var batch = new AtomicEvidenceBatch(rubric.Sha256, EvidenceFragmentCatalog.Create("abcde"),
            [new AtomicEvidence("item-0-0", AtomicEvidenceState.Supported, ["E0001"], "Observed evidence.")]);
        var verifier = new AtomicEvidenceVerifier(runner, new AtomicRubricScorer(), new CreditRiskEstimator(),
            new AdaptiveVerificationPolicy(), NullLogger<AtomicEvidenceVerifier>.Instance, options);
        await Assert.ThrowsAsync<ArgumentException>(() => verifier.VerifyAsync("abcd", rubric, batch, false));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => verifier.VerifyAsync("abc", rubric, batch, false));
        Assert.Equal("Invalid initial evidence context.", error.Message);
        Assert.Equal(0, runner.Calls);
    }

    private static AtomicRubric Rubric(int criteria, int items) => new("assignment", "v1", 10,
        Enumerable.Range(0, criteria).Select(index => new AtomicRubricCriterion($"criterion-{index}", items, 1,
            Enumerable.Range(0, items).Select(item => new AtomicRubricItem(
                $"item-{index}-{item}", 1, "Requirement", "Evidence rule")).ToArray())).ToArray());

    private sealed class NoModelCallsRunner : IStructuredPromptRunner
    {
        public int Calls { get; private set; }

        public Task<PromptOutput<T>> RunAsync<T>(string prompt, object input, CancellationToken cancellationToken)
        {
            Calls++;
            throw new InvalidOperationException("Invalid input must not reach the model.");
        }
    }
}
