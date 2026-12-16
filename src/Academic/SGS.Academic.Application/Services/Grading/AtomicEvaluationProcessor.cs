using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using SemanticAnalysis.Service.Protos;
using SGS.Application.Services.Document.Storage;
using SGS.DbContext.Data;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.Domain.Entities;
using SGS.SemanticAnalysis.Client;

namespace SGS.Application.Services.Grading;

public sealed record AtomicEvaluationOutcome(AtomicEvaluationStatus Status, string? FailureCode = null,
    byte[]? ResponsePayload = null);

/// <summary>Executes a claimed job once. The semantic service remains the sole scorer.</summary>
public sealed class AtomicEvaluationProcessor(AppDbContext db, TeacherAssignmentAccess access,
    IDocumentProcessingClient documents, ISemanticAnalysisClient semantic, AtomicEvaluationOptions options)
{
    private const int MaxCanonicalCharacters = 100_000;
    private const int MaxResponseBytes = 4 * 1024 * 1024;

    public async Task<AtomicEvaluationOutcome> ExecuteAsync(Guid jobId, CancellationToken token)
    {
        var job = await db.AtomicEvaluationJobs.SingleAsync(j => j.Id == jobId, token);
        if (job.Status != AtomicEvaluationStatus.Running)
        {
            return new(AtomicEvaluationStatus.Interrupted, "job_not_running");
        }

        if (!options.Enabled || job.Model != options.Model || job.Provider != options.Provider ||
            job.MaxTokens != options.MaxTokens || job.ReviewBudget != options.ReviewBudget)
        {
            return Failed("configuration_changed");
        }

        if (!await access.CanManageAsync(job.RequestedByUserId, job.AssignmentId, token))
        {
            return Failed("teacher_access_revoked");
        }

        var document = await db.Documents.AsNoTracking().SingleOrDefaultAsync(d => d.Id == job.DocumentId, token);
        var version = await db.AtomicRubricVersions.AsNoTracking().SingleOrDefaultAsync(v =>
            v.Id == job.RubricVersionId && v.AssignmentId == job.AssignmentId, token);
        if (document is null || document.AssignmentId != job.AssignmentId || version is null ||
            RemoteStorageReference.GetId(document.FilePath) != job.StorageId ||
            await db.Grades.AnyAsync(g => g.DocumentId == job.DocumentId, token))
        {
            return Failed("submission_or_rubric_changed");
        }

        var definition = AtomicRubricDefinitionCodec.Read(version);
        var rubric = AtomicRubricDefinitionCodec.ToGrpc(version);
        // OCR extraction may also perform explicitly enabled, bounded visual recognition.
        var snapshot = await documents.ExtractAsync(new ExtractDocumentRequest
        {
            StorageId = job.StorageId,
            Mode = DocumentExtractionMode.Ocr
        }, new CallOptions(deadline: DateTime.UtcNow.AddMinutes(5), cancellationToken: token));

        if (snapshot.CalculateSize() > DocumentTransferLimits.MaxSnapshotMessageBytes ||
            snapshot.StorageId != job.StorageId || !IsHash(snapshot.SnapshotId) ||
            !IsHash(snapshot.SourceSha256) || string.IsNullOrWhiteSpace(snapshot.ExtractionProfile) ||
            snapshot.Format != DocumentFormat.Pdf || snapshot.Mode != DocumentExtractionMode.Ocr ||
            snapshot.EvidenceFormat != "sgs-structured-v2")
        {
            return Failed("invalid_extraction_identity");
        }

        // Persist the exact wire snapshot before making a grading model call. It is a private audit copy;
        // DocumentProcessing still owns the original document and extraction snapshot.
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        await db.SaveChangesAsync(token);

        if (snapshot.HasFailure || snapshot.Status is not (DocumentExtractionStatus.Complete or DocumentExtractionStatus.Partial) ||
            snapshot.PageCount <= 0 || string.IsNullOrWhiteSpace(snapshot.CanonicalText))
        {
            return new(AtomicEvaluationStatus.NoScore, "extraction_unavailable");
        }

        if (snapshot.CanonicalText.Length > MaxCanonicalCharacters)
        {
            return new(AtomicEvaluationStatus.NoScore, "context_too_large");
        }

        string contextHash = Hash(snapshot.CanonicalText);
        if (!snapshot.HasContextSha256 || snapshot.ContextSha256 != contextHash)
        {
            return Failed("extraction_context_mismatch");
        }

        // Recheck persisted cancellation and current authorization immediately before paid grading.
        await db.Entry(job).ReloadAsync(token);
        if (job.Status != AtomicEvaluationStatus.Running)
        {
            return new(AtomicEvaluationStatus.Interrupted, "job_not_running");
        }

        if (!await access.CanManageAsync(job.RequestedByUserId, job.AssignmentId, token) ||
            await db.Grades.AnyAsync(g => g.DocumentId == job.DocumentId, token))
        {
            return Failed("submission_no_longer_eligible");
        }

        token.ThrowIfCancellationRequested();
        var request = AtomicGradingRequestBuilder.Create(definition.Question, snapshot.CanonicalText, rubric,
            snapshot.Status == DocumentExtractionStatus.Partial, job.Model, job.Provider, job.MaxTokens,
            verify: true, compactVerificationContext: true);
        request.CriterionReviewBudget = (uint)job.ReviewBudget;

        // Exactly one atomic RPC; no E0, legacy summary, automatic retry or separate E2 call.
        using var modelDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        modelDeadline.CancelAfter(TimeSpan.FromMinutes(10));
        var response = await semantic.EvaluateAtomicDocumentAsync(request, modelDeadline.Token);
        return ClassifyResponse(request, response, contextHash);
    }

    // Validate the response envelope and bounds, not semantic correctness. Persist the exact
    // returned evidence/risk/diagnostics even for abstentions or invalid responses for audit.
    public static AtomicEvaluationOutcome ClassifyResponse(AtomicDocumentRequest request,
        AtomicDocumentResponse response, string contextHash)
    {
        if (response.CalculateSize() > MaxResponseBytes)
        {
            return Failed("response_too_large");
        }

        byte[] payload = response.ToByteArray();
        AtomicEvaluationOutcome Invalid(string code) => new(AtomicEvaluationStatus.Failed, code, payload);
        if (response.ContextSha256 != contextHash || !IsHash(response.RubricSha256) ||
            response.ModelCalls.Count > 2 || response.ModelCalls.Any(c => c.Diagnostics is null ||
                c.Diagnostics.Requests is < 0 or > 1 || c.Prompt is not ("EvaluateAtomicRubric" or "VerifyAtomicRubric" or "VerifyAtomicRubricCompact")) ||
            response.VerificationInvocations is < 0 or > 1)
        {
            return Invalid("invalid_atomic_response");
        }

        if (response.Verified is null || !response.Verified.HasCandidateScore)
        {
            return new(AtomicEvaluationStatus.NoScore, "atomic_no_score", payload);
        }

        if (!ValidPass(response.Initial, request.Rubric, "llm-atomic-v2") ||
            !ValidPass(response.Verified, request.Rubric, "adaptive-verified-compact-v1"))
        {
            return Invalid("invalid_candidate_contract");
        }

        var initial = response.ModelCalls.Where(c => c.Prompt == "EvaluateAtomicRubric").ToArray();
        var verify = response.ModelCalls.Where(c => c.Prompt is "VerifyAtomicRubric" or "VerifyAtomicRubricCompact").ToArray();
        if (initial.Length != 1 || !MatchesRoute(initial[0].Diagnostics, request) || verify.Length > 1)
        {
            return Invalid("invalid_model_route");
        }

        switch (response.VerificationStatus)
        {
            case "completed" when verify.Length == 1 && response.VerificationInvocations == 1 &&
                                   MatchesRoute(verify[0].Diagnostics, request):
            case "skipped" when verify.Length == 0 && response.VerificationInvocations == 0:
                return new(AtomicEvaluationStatus.ReviewRequired, null, payload);
            case "failed":
                // Preserve a valid conservative E2 candidate for explicit teacher review.
                // The failure is visible; this is never an approved grade.
                return new(AtomicEvaluationStatus.ReviewRequired, "verification_failed", payload);
            default:
                return Invalid("invalid_verification_contract");
        }
    }

    private static bool MatchesRoute(ModelCallDiagnostics d, AtomicDocumentRequest request) =>
        d.TransportComparable && d.Requests == 1 && d.HttpStatus == 200 && d.FinishReason == "stop" &&
        d.Model == request.ExpectedModel && string.Equals(d.Provider, request.ExpectedProvider, StringComparison.OrdinalIgnoreCase);

    private static bool ValidPass(AtomicPassResult? pass, AtomicRubricInput rubric, string method)
    {
        if (pass is null || !pass.HasCandidateScore || pass.MethodVersion != method ||
            !pass.RequiresTeacherReview || pass.MaxScore != rubric.MaxScore ||
            !double.IsFinite(pass.CandidateScore) || pass.CandidateScore < 0 || pass.CandidateScore > rubric.MaxScore ||
            !double.IsFinite(pass.UnresolvedCredit) || pass.UnresolvedCredit < 0 ||
            !double.IsFinite(pass.ConditionalUpperScore) || pass.ConditionalUpperScore > rubric.MaxScore + 1e-8 ||
            Math.Abs(pass.CandidateScore + pass.UnresolvedCredit - pass.ConditionalUpperScore) > 1e-8 ||
            !double.IsFinite(pass.RiskIndicator) || pass.RiskIndicator is < 0 or > 1 ||
            pass.Criteria.Count != rubric.Criteria.Count ||
            !pass.Criteria.Select(c => c.Id).ToHashSet(StringComparer.Ordinal).SetEquals(rubric.Criteria.Select(c => c.Id)))
        {
            return false;
        }

        foreach (var criterion in pass.Criteria)
        {
            var expected = rubric.Criteria.Single(c => c.Id == criterion.Id);
            if (criterion.MaxScore != expected.MaxScore || !double.IsFinite(criterion.ConfirmedPoints) ||
                criterion.ConfirmedPoints < 0 || criterion.ConfirmedPoints > expected.MaxScore + 1e-8 ||
                criterion.Items.Count != expected.Items.Count || criterion.Items.Any(i => i.Judgment is null) ||
                !criterion.Items.Select(i => i.Judgment.ItemId).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(expected.Items.Select(i => i.Id)))
            {
                return false;
            }
        }

        return true;
    }

    private static AtomicEvaluationOutcome Failed(string code) => new(AtomicEvaluationStatus.Failed, code);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static bool IsHash(string value) => value.Length == 64 && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
