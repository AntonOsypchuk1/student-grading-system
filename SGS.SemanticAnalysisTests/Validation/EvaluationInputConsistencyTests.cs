using Microsoft.Extensions.Logging.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Evaluation.Providers;
using SemanticAnalysis.Service.Evaluation.Risk;
using SemanticAnalysis.Service.Evaluation.Scoring;
using SemanticAnalysis.Service.Evaluation.Verification;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SemanticAnalysis.Service.Validation;
using SGS.Evidence;

namespace SGS.SemanticAnalysisTests.Validation;

public sealed class EvaluationInputConsistencyTests
{
    private const string AtomicError = "Invalid atomic evaluation input or size.";

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10_001, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 100_001)]
    public async Task InvalidText_IsRejectedByBothValidatorsAndDirectProvider(int questionLength, int documentLength)
    {
        string question = new('q', questionLength);
        string document = new('d', documentLength);
        var rubric = Rubric();
        var atomicInput = new AtomicEvaluationValidationInput(question, document, rubric);
        var atomicResult = new AtomicEvaluationInputValidator(TestEvaluationSettings.Default).Validate(atomicInput);
        var request = EvaluationTests.Request(document) with { Question = question };
        var result = new EvaluationRequestValidator(TestEvaluationSettings.Default).Validate(new EvaluationValidationInput(request, true));
        Assert.Equal(AtomicError, Assert.Single(atomicResult.Errors).ErrorMessage);
        Assert.False(result.IsValid);

        var runner = new NoModelCallsRunner();
        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            new AtomicEvidenceProvider(runner, TestEvaluationSettings.Default).CollectAsync(question, document, rubric));
        Assert.Equal("A question and usable full document text within service limits are required.", error.Message);
        Assert.Equal(0, runner.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10_001)]
    public async Task InvalidQuestion_IsRejectedByDirectVerifierBeforeModelInvocation(int questionLength)
    {
        var rubric = Rubric();
        var batch = new AtomicEvidenceBatch(rubric.Sha256, EvidenceFragmentCatalog.Create("Evidence."),
            [new AtomicEvidence("item", AtomicEvidenceState.Supported, ["E0001"], "Observed evidence.")]);
        var runner = new NoModelCallsRunner();
        var verifier = new AtomicEvidenceVerifier(runner, new AtomicRubricScorer(), new CreditRiskEstimator(),
            new AdaptiveVerificationPolicy(), NullLogger<AtomicEvidenceVerifier>.Instance, TestEvaluationSettings.Default);

        var error = await Assert.ThrowsAsync<ArgumentException>(() =>
            verifier.VerifyAsync(new string('q', questionLength), rubric, batch, false));
        Assert.Equal("question", error.ParamName);
        Assert.StartsWith("A question within the service limits is required.", error.Message);
        Assert.Equal(0, runner.Calls);
    }

    private static AtomicRubric Rubric() => new("assignment", "v1", 10,
        [new AtomicRubricCriterion("criterion", 10, 1,
            [new AtomicRubricItem("item", 10, "Requirement", "Evidence rule")])]);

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
