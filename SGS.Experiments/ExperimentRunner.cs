using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using SemanticAnalysis.Service.Protos;
using SGS.Application.Models.DocumentProcessing;
using SGS.Grading;

namespace SGS.Experiments;

public enum AttemptStatus { Scored, ExtractionUnavailable, InputTooLong, NoScore, InvalidResponse, RpcFailure }

public sealed record EvaluationAttempt(
    string CaseId,
    WorkType WorkType,
    ReferenceKind ReferenceKind,
    int Repetition,
    AttemptStatus Status,
    ExtractionStatus ExtractionStatus,
    double MaxScore,
    double? ReferenceScore,
    double? Score,
    bool RequiresReview,
    double? RiskIndicator,
    double? LatencyMs,
    string? MethodVersion,
    string? Failure,
    JsonElement? Response,
    IReadOnlyList<CriterionComparison>? CriterionComparisons = null)
{
    public RetrievalTrace? Retrieval { get; init; }
    public string? InputMode { get; init; }
    public int? PageCount { get; init; }

    // A zero predicted from incomplete evidence is not a confirmed absence of credit.
    public IReadOnlyList<string> UncertainZeroCriterionIds { get; init; } = [];
}

public sealed record CriterionComparison(string CriterionId, double MaxScore, double ReferenceScore, double? Score);

public static class CriterionComparisonBuilder
{
    public static IReadOnlyList<CriterionComparison>? Build(BenchmarkCase c, IEnumerable<(string Id, double Score)> results)
    {
        if (c.Reference.Criteria is null)
        {
            return null;
        }

        var scores = results.ToLookup(r => r.Id, StringComparer.Ordinal);
        var rubric = c.Criteria.ToDictionary(x => x.Id, StringComparer.Ordinal);
        return c.Reference.Criteria.Select(label =>
        {
            var criterion = rubric[label.CriterionId];
            var matches = scores[label.CriterionId].ToArray();
            double? score = matches.Length == 1 && double.IsFinite(matches[0].Score) && matches[0].Score is >= 0 and <= 1
                ? matches[0].Score * criterion.MaxScore : null;
            return new CriterionComparison(label.CriterionId, criterion.MaxScore, label.Score, score);
        }).ToArray();
    }
}

public sealed class ExperimentRunner(
    Func<EvaluateDocumentRequest, CancellationToken, Task<EvaluateDocumentResponse>> evaluate,
    EvidenceContextSelector? selector = null)
{
    public async IAsyncEnumerable<EvaluationAttempt> RunAsync(PreparedDataset prepared, string pipeline, int repetitions,
        [EnumeratorCancellation] CancellationToken cancellationToken = default, int delayBetweenRequestsMs = 0)
    {
        DatasetPreparer.Validate(prepared.Dataset);
        
        if (string.IsNullOrWhiteSpace(pipeline) || repetitions < 1)
        {
            throw new ArgumentException("A pipeline and positive repetition count are required.");
        }
        if (selector is not null)
        {
            RetrievalGradingPolicy.ValidatePipeline(pipeline);
        }
        if (delayBetweenRequestsMs is < 0 or > 60000)
        {
            throw new ArgumentOutOfRangeException(nameof(delayBetweenRequestsMs));
        }

        if (prepared.Submissions.Count != prepared.Dataset.Cases.Count ||
            prepared.Submissions.Select(s => s.CaseId).Distinct(StringComparer.Ordinal).Count() != prepared.Submissions.Count ||
            !prepared.Dataset.Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal)
                .SetEquals(prepared.Submissions.Select(s => s.CaseId)))
        {
            throw new InvalidDataException("Prepared submissions must match dataset case IDs exactly.");
        }
        
        var submissions = prepared.Submissions.ToDictionary(s => s.CaseId, StringComparer.Ordinal);
        bool firstAttempt = true;
        
        // Interleave cases by repetition instead of running all repetitions per case consecutively.
        for (int repetition = 1; repetition <= repetitions; repetition++)
        {
            foreach (var c in prepared.Dataset.Cases)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!firstAttempt && delayBetweenRequestsMs > 0)
                {
                    await Task.Delay(delayBetweenRequestsMs, cancellationToken);
                }

                firstAttempt = false;
                yield return await EvaluateOneAsync(c, submissions[c.Id], pipeline, repetition, cancellationToken);
            }
        }
    }

    public Task<EvaluationAttempt> EvaluatePageInputAsync(BenchmarkCase c, PreparedCase submission,
        PageComparisonInput input, int repetition, CancellationToken cancellationToken = default)
    {
        if (selector is not null)
        {
            throw new InvalidOperationException("The full-input comparison must not use retrieval.");
        }

        return EvaluateOneAsync(c, submission, GradingStrategies.PageEvidence, repetition, cancellationToken, input);
    }

    private async Task<EvaluationAttempt> EvaluateOneAsync(BenchmarkCase c, PreparedCase submission,
        string pipeline, int repetition, CancellationToken cancellationToken, PageComparisonInput? pageInput = null)
    {
        var context = selector?.Select(c, submission);
        var trace = context?.Trace;
        EvaluationAttempt Failed(AttemptStatus status, string reason, double? elapsed = null, JsonElement? response = null) =>
            new(c.Id, c.WorkType, c.Reference.Kind, repetition, status, submission.Status, c.MaxScore,
                c.Reference.Score, null, true, null, elapsed, null, reason, response,
                CriterionComparisonBuilder.Build(c, []))
            { Retrieval = trace, InputMode = pageInput?.Mode, PageCount = pageInput?.PageCount };

        if (context is not null && context.Text is null)
        {
            return Failed(AttemptStatus.ExtractionUnavailable, context.Trace.FallbackReason ?? "Evidence unavailable.");
        }
        bool nativePdf = pageInput?.Mode == PageInputContract.NativePdf;
        string documentText = pageInput?.Text ?? context?.Text ?? submission.Text;
        if (pageInput?.Failure is not null)
        {
            return Failed(AttemptStatus.ExtractionUnavailable, pageInput.Failure);
        }

        if (!nativePdf && (submission.Status == ExtractionStatus.Unreadable || string.IsNullOrWhiteSpace(documentText)))
        {
            return Failed(AttemptStatus.ExtractionUnavailable, "Submission has no usable extracted text.");
        }
        
        if (documentText.Length > 100_000)
        {
            return Failed(AttemptStatus.InputTooLong, "Document context RPC limit exceeded; input was not truncated.");
        }

        var request = new EvaluateDocumentRequest
        {
            DocumentText = documentText, Question = c.Question, MaxScore = c.MaxScore, Pipeline = pipeline,
            PartialExtraction = !nativePdf && submission.Status == ExtractionStatus.Partial,
            PageCount = pageInput?.PageCount ?? 0,
            PdfContent = pageInput?.Pdf ?? ByteString.Empty,
            Criteria = { c.Criteria.Select(criterion => new EvaluationCriterion
            {
                Id = criterion.Id, Description = criterion.Description, MaxScore = criterion.MaxScore, Weight = criterion.Weight,
                Concepts = { criterion.Concepts.Select(concept => new ExpectedConcept
                {
                    Id = concept.Id, Required = concept.Required, Alternatives = { concept.Alternatives }
                }) }
            }) }
        };
        
        // Reference grades and provenance never enter the service request.
        var watch = Stopwatch.StartNew();
        EvaluateDocumentResponse response;
        
        try
        {
            if (trace is not null)
            {
                trace = trace with { RpcCalls = 1 };
            }
            response = await evaluate(request, cancellationToken);
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(AttemptStatus.RpcFailure, ex.StatusCode.ToString(), watch.Elapsed.TotalMilliseconds);
        }
        catch (RpcException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        cancellationToken.ThrowIfCancellationRequested();
        watch.Stop();
        
        using var json = JsonDocument.Parse(JsonFormatter.Default.Format(response));
        var raw = json.RootElement.Clone();
        
        if (!response.HasScore)
        {
            return Failed(AttemptStatus.NoScore, "Evaluator returned no grade.", watch.Elapsed.TotalMilliseconds, raw)
                with { RiskIndicator = double.IsFinite(response.RiskIndicator) && response.RiskIndicator is >= 0 and <= 1
                    ? response.RiskIndicator : null, MethodVersion = response.MethodVersion };
        }
        
        if (response.MaxScore != c.MaxScore || !double.IsFinite(response.Score) || response.Score < 0 ||
            response.Score > c.MaxScore || !double.IsFinite(response.RiskIndicator) || response.RiskIndicator is < 0 or > 1)
        {
            return Failed(AttemptStatus.InvalidResponse, "Invalid response score, scale or risk indicator.",
                watch.Elapsed.TotalMilliseconds, raw);
        }
        
        bool requiresReview = response.RequiresTeacherReview;
        IReadOnlyList<string> uncertainZeroCriterionIds = [];
        if (pageInput is not null)
        {
            if (!RetrievalGradingPolicy.IsValidResponse(c, pipeline, response, documentText) ||
                !response.RequiresTeacherReview || response.ModelCall?.TransportComparable != true ||
                response.Criteria.SelectMany(row => row.Evidence).SelectMany(e => e.PageObservations)
                    .Any(p => p.Page < 1 || p.Page > pageInput.PageCount || string.IsNullOrWhiteSpace(p.Observation)))
            {
                return Failed(AttemptStatus.InvalidResponse, "Invalid page-evidence response or model routing.", watch.Elapsed.TotalMilliseconds, raw);
            }

            if (!nativePdf && submission.Status == ExtractionStatus.Partial)
            {
                uncertainZeroCriterionIds = response.Criteria.Where(row => row.NormalizedScore == 0).Select(row => row.Id).ToArray();
            }
        }
        if (context is not null)
        {
            if (!RetrievalGradingPolicy.IsValidResponse(c, pipeline, response, documentText))
            {
                return Failed(AttemptStatus.InvalidResponse, "Invalid criterion evidence.", watch.Elapsed.TotalMilliseconds, raw);
            }
            var quotes = EvidenceContextSelector.ResolveQuotes(response, context, submission);
            trace = trace! with { Quotes = quotes };
            // Keep a validated prediction for analysis, but never accept an uncertain zero automatically.
            bool hasUnknownZero = EvidenceContextSelector.HasUnknownZero(response, context, submission);
            if (hasUnknownZero)
            {
                uncertainZeroCriterionIds = response.Criteria
                    .Where(criterion => criterion.NormalizedScore == 0)
                    .Select(criterion => criterion.Id)
                    .ToArray();
            }
            requiresReview = hasUnknownZero || RetrievalGradingPolicy.RequiresReview(response, context, submission, quotes);
        }

        return new(c.Id, c.WorkType, c.Reference.Kind, repetition, AttemptStatus.Scored, submission.Status, c.MaxScore,
            c.Reference.Score, response.Score, requiresReview, response.RiskIndicator,
            watch.Elapsed.TotalMilliseconds, response.MethodVersion, null, raw,
            CriterionComparisonBuilder.Build(c, response.Criteria.Select(r => (r.Id, r.NormalizedScore))))
        {
            Retrieval = trace,
            InputMode = pageInput?.Mode,
            PageCount = pageInput?.PageCount,
            UncertainZeroCriterionIds = uncertainZeroCriterionIds
        };
    }
}
