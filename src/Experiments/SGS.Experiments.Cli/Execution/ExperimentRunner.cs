using System.Diagnostics;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Models;
using SGS.Experiments.Mappings;
using SGS.Grading;
using SGS.Experiments.Models;

namespace SGS.Experiments.Execution;

public sealed class ExperimentRunner(
    Func<EvaluateDocumentRequest, CancellationToken, Task<EvaluateDocumentResponse>> evaluate)
{
    public async Task<EvaluationAttempt> EvaluatePageInputAsync(BenchmarkCase c, PreparedCase submission,
        PageComparisonInput input, int repetition, CancellationToken cancellationToken = default)
    {
        EvaluationAttempt Failed(AttemptStatus status, string reason, double? elapsed = null, JsonElement? response = null) =>
            new(c.Id, c.WorkType, c.Reference.Kind, repetition, status, submission.Status, c.MaxScore,
                c.Reference.Score, null, true, null, elapsed, null, reason, response,
                CriterionComparisonBuilder.Build(c, []))
            { InputMode = input.Mode, PageCount = input.PageCount };

        bool nativePdf = input.Mode == PageInputContract.NativePdf;
        string documentText = input.Text;
        if (input.Failure is not null)
        {
            return Failed(AttemptStatus.ExtractionUnavailable, input.Failure);
        }
        if (!nativePdf && (submission.Status == ExtractionStatus.Unreadable || string.IsNullOrWhiteSpace(documentText)))
        {
            return Failed(AttemptStatus.ExtractionUnavailable, "Submission has no usable extracted text.");
        }
        if (documentText.Length > 100_000)
        {
            return Failed(AttemptStatus.InputTooLong, "Document context RPC limit exceeded; input was not truncated.");
        }

        var request = c.ToGrpcRequest(input, !nativePdf && submission.Status == ExtractionStatus.Partial);
        var watch = Stopwatch.StartNew();
        EvaluateDocumentResponse response;
        try
        {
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
        if (!CriterionResponseValidator.IsValidResponse(c, response) ||
            !response.RequiresTeacherReview || response.ModelCall?.TransportComparable != true ||
            response.Criteria.SelectMany(row => row.Evidence).SelectMany(e => e.PageObservations)
                .Any(p => p.Page < 1 || p.Page > input.PageCount || string.IsNullOrWhiteSpace(p.Observation)))
        {
            return Failed(AttemptStatus.InvalidResponse, "Invalid page-evidence response or model routing.", watch.Elapsed.TotalMilliseconds, raw);
        }

        IReadOnlyList<string> uncertainZeroCriterionIds = !nativePdf && submission.Status == ExtractionStatus.Partial
            ? response.Criteria.Where(row => row.NormalizedScore == 0).Select(row => row.Id).ToArray() : [];
        return new(c.Id, c.WorkType, c.Reference.Kind, repetition, AttemptStatus.Scored, submission.Status, c.MaxScore,
            c.Reference.Score, response.Score, response.RequiresTeacherReview, response.RiskIndicator,
            watch.Elapsed.TotalMilliseconds, response.MethodVersion, null, raw,
            CriterionComparisonBuilder.Build(c, response.Criteria.Select(r => (r.Id, r.NormalizedScore))))
        {
            InputMode = input.Mode,
            PageCount = input.PageCount,
            UncertainZeroCriterionIds = uncertainZeroCriterionIds
        };
    }
}
