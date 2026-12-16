using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Google.Protobuf;
using SemanticAnalysis.Service.Protos;
using SGS.Application.DTOs;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.Domain.Entities;
using SGS.SemanticAnalysis.Client;

namespace SGS.Application.Services.Grading;

// Read-side validation and projection only. Never runs extraction, grading, or provider calls.
internal static partial class AtomicEvaluationResultProjection
{
    private const int MaxResponseBytes = 4 * 1024 * 1024;
    private const int MaxContextCharacters = 100_000;

    internal static AtomicEvaluationResultDto Empty(AtomicEvaluationJobDto job, string availability,
        string? integrityFailure = null) => new(job, availability, integrityFailure, null, null,
            null, null, null, null, [], []);

    internal static AtomicEvaluationResultDto Create(AtomicEvaluationJob job, AtomicRubricVersion? version, bool manualPublished = false)
    {
        var status = AtomicEvaluationJobService.ToDto(job);
        if (job.Status is AtomicEvaluationStatus.Queued or AtomicEvaluationStatus.Running or AtomicEvaluationStatus.CancellationRequested)
        {
            return Empty(status, "pending");
        }

        if (job.CanFinalizeManually() || manualPublished)
        {
            if (version is null || version.Id != job.RubricVersionId || version.AssignmentId != job.AssignmentId)
            {
                throw Invalid();
            }

            var rubricVersion = new AtomicRubricVersionDto(version.Id, version.AssignmentId, version.PublishedByUserId,
                version.PublishedAtUtc, version.DefinitionFormat, version.DefinitionSha256, AtomicRubricDefinitionCodec.Read(version));
            return Empty(status, "manual") with
            {
                Rubric = rubricVersion,
                Extraction = ReadManualExtraction(job),
                ModelCalls = ReadFailedModelCalls(job)
            };
        }

        var extraction = ReadExtraction(job);
        var summary = extraction is null ? null : Summarize(extraction);
        if (job.Status is not (AtomicEvaluationStatus.ReviewRequired or AtomicEvaluationStatus.Finalized))
        {
            // Even if a cancelled/failed job retained a response, do not project any candidate.
            return Empty(status, "unavailable") with { Extraction = summary };
        }

        if (version is null || version.Id != job.RubricVersionId || version.AssignmentId != job.AssignmentId ||
            extraction is null || extraction.HasFailure ||
            extraction.Status is not (DocumentExtractionStatus.Complete or DocumentExtractionStatus.Partial) ||
            extraction.PageCount <= 0 || string.IsNullOrWhiteSpace(extraction.CanonicalText) ||
            extraction.CanonicalText.Length > MaxContextCharacters || !extraction.HasContextSha256 ||
            job.ResponsePayload is not { Length: > 0 and <= MaxResponseBytes })
        {
            throw Invalid();
        }

        var definition = AtomicRubricDefinitionCodec.Read(version);
        var rubric = AtomicRubricDefinitionCodec.ToGrpc(version);
        var request = AtomicGradingRequestBuilder.Create(definition.Question, extraction.CanonicalText, rubric,
            extraction.Status == DocumentExtractionStatus.Partial, job.Model, job.Provider, job.MaxTokens,
            verify: true, compactVerificationContext: true);
        request.CriterionReviewBudget = (uint)job.ReviewBudget;
        var response = AtomicDocumentResponse.Parser.ParseFrom(job.ResponsePayload);
        // Reuse the existing admission contract; this is not a second scoring implementation.
        if (AtomicEvaluationProcessor.ClassifyResponse(request, response, extraction.ContextSha256).Status !=
            AtomicEvaluationStatus.ReviewRequired)
        {
            throw Invalid();
        }

        var evidence = ReadEvidence(extraction, response);
        var ids = evidence.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var published = new AtomicRubricVersionDto(version.Id, version.AssignmentId, version.PublishedByUserId,
            version.PublishedAtUtc, version.DefinitionFormat, version.DefinitionSha256, definition);
        return new(status, "available", null, summary, published, response.RubricSha256,
            Pass(response.Initial, ids), Pass(response.Verified, ids), Verification(response, ids), evidence,
            response.ModelCalls.Select(ModelCall).ToArray());
    }

    private static AtomicExtractionSummaryDto? ReadManualExtraction(AtomicEvaluationJob job)
    {
        try
        {
            var extraction = ReadExtraction(job);
            return extraction is null ? null : Summarize(extraction);
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidProtocolBufferException)
        {
            // Manual grading uses the original PDF, even when the stored OCR snapshot is unusable.
            return null;
        }
    }

    private static AtomicModelCallDto[] ReadFailedModelCalls(AtomicEvaluationJob job)
    {
        if (job.ResponsePayload is not { Length: > 0 and <= MaxResponseBytes } payload)
        {
            return [];
        }

        try
        {
            return AtomicDocumentResponse.Parser.ParseFrom(payload).ModelCalls
                .Where(c => c.Diagnostics is not null).Take(3).Select(ModelCall).ToArray();
        }
        catch (InvalidProtocolBufferException)
        {
            return [];
        }
    }

    private static ExtractionSnapshot? ReadExtraction(AtomicEvaluationJob job)
    {
        if (job.ExtractionPayload is null && job.ExtractionSnapshotId is null)
        {
            return null;
        }

        if (job.ExtractionPayload is not { Length: > 0 and <= DocumentTransferLimits.MaxSnapshotMessageBytes })
        {
            throw Invalid();
        }

        var s = ExtractionSnapshot.Parser.ParseFrom(job.ExtractionPayload);
        if (s.SnapshotId != job.ExtractionSnapshotId || s.StorageId != job.StorageId ||
            !IsHash(s.SnapshotId) || !IsHash(s.SourceSha256) || string.IsNullOrWhiteSpace(s.ExtractionProfile) ||
            s.EvidenceFormat != "sgs-structured-v2" || s.Mode != DocumentExtractionMode.Ocr ||
            s.Format != DocumentFormat.Pdf || s.PageCount < 0 ||
            (s.HasContextSha256 && s.ContextSha256 != Hash(s.CanonicalText)) ||
            (!s.HasContextSha256 && !string.IsNullOrEmpty(s.CanonicalText)))
        {
            throw Invalid();
        }

        return s;
    }

    private static AtomicExtractionSummaryDto Summarize(ExtractionSnapshot s) => new(s.SnapshotId, s.SourceSha256,
        s.HasContextSha256 ? s.ContextSha256 : null, s.ExtractionProfile, s.EvidenceFormat, s.Mode.ToString(),
        s.Format.ToString(), s.Status.ToString(), s.PageCount, s.HasFailure, s.Warnings.ToArray());

    private static AtomicEvidenceFragmentDto[] ReadEvidence(ExtractionSnapshot snapshot, AtomicDocumentResponse response)
    {
        var text = snapshot.CanonicalText;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        // Generated page markers are protocol metadata. Ordinary marker-like student lines are escaped.
        // Only report locations also present in the persisted source metadata; never invent a page.
        var knownPages = snapshot.Sources.Where(s => s.HasPageNumber && s.PageNumber > 0 && s.PageNumber <= snapshot.PageCount)
            .Select(s => s.PageNumber).ToHashSet();
        (int Offset, int Page)[] markers = text.StartsWith("[SGS evidence v2]\n\n", StringComparison.Ordinal)
            ? PageMarkers().Matches(text).Cast<Match>()
                .Select(m => (Offset: m.Index, Page: int.TryParse(m.Groups[1].Value, out int page) ? page : 0)).ToArray()
            : [];
        var pages = markers.Select((m, i) => (m.Offset,
            End: i + 1 < markers.Length ? markers[i + 1].Offset : text.Length, m.Page)).ToArray();
        var result = new List<AtomicEvidenceFragmentDto>(response.Fragments.Count);
        foreach (var f in response.Fragments)
        {
            if (string.IsNullOrWhiteSpace(f.Id) || !ids.Add(f.Id) || string.IsNullOrEmpty(f.Text) ||
                f.StartOffset < 0 || f.StartOffset > text.Length || f.Text.Length > text.Length - f.StartOffset ||
                !text.AsSpan(f.StartOffset, f.Text.Length).SequenceEqual(f.Text.AsSpan()))
            {
                throw Invalid();
            }

            int end = f.StartOffset + f.Text.Length;
            var pageNumbers = pages.Where(p => p.Offset < end && p.End > f.StartOffset && knownPages.Contains(p.Page))
                .Select(p => p.Page).Distinct().ToArray();
            result.Add(new(f.Id, f.Text, f.StartOffset, pageNumbers));
        }

        return result.ToArray();
    }

    private static AtomicJudgmentDto Judgment(AtomicItemJudgment j, HashSet<string> evidence) => new(j.ItemId,
        j.State, j.Explanation, j.EvidenceIds.ToArray(), j.EvidenceIds.Where(id => !evidence.Contains(id)).Distinct().ToArray(),
        j.DistinctProof is { } p ? new AtomicDistinctProofDto(p.EvidenceId, p.Text, evidence.Contains(p.EvidenceId)) : null);

    private static AtomicEvaluationPassDto Pass(AtomicPassResult p, HashSet<string> evidence) => new(p.MethodVersion,
        Finite(p.CandidateScore), Finite(p.MaxScore), Finite(p.UnresolvedCredit), Finite(p.ConditionalUpperScore),
        Finite(p.RiskIndicator), p.HasEvidenceRiskIndicator ? Finite(p.EvidenceRiskIndicator) : null,
        p.RequiresTeacherReview, Finite(p.LatencyMs), p.Criteria.Select(c => new AtomicCriterionEvaluationDto(c.Id,
            Finite(c.MaxScore), Finite(c.ConfirmedPoints), Finite(c.UnresolvedPoints), Risk(c.Risk),
            c.Items.Select(i => new AtomicItemEvaluationDto(Judgment(i.Judgment, evidence), i.EffectiveState,
                Finite(i.EffectiveCredit), i.Issue, Finite(i.Uncertainty), Finite(i.SemanticUncertainty),
                Finite(i.ExtractionUncertainty), i.Factors.ToArray())).ToArray())).ToArray(), ReviewPlan(p.CriterionReviewPlan));

    private static AtomicCriterionRiskDto? Risk(AtomicCriterionRisk? r) => r is null ? null : new(
        Finite(r.Indicator), Finite(r.Contribution), Finite(r.EffectiveCredit), Finite(r.UnresolvedCredit),
        Finite(r.MaximumItemUncertainty), r.HasCriticalConflict,
        r.HasDistinctProofGapFraction ? Finite(r.DistinctProofGapFraction) : null,
        r.HasEvidenceRiskIndicator ? Finite(r.EvidenceRiskIndicator) : null,
        r.HasEvidenceRiskContribution ? Finite(r.EvidenceRiskContribution) : null, r.Factors.ToArray());

    private static AtomicReviewPlanDto? ReviewPlan(AtomicCriterionReviewPlan? p) => p is null ? null : new(
        p.PolicyVersion, p.RequestedBudget, p.RecommendedCount, p.MandatoryCount, p.BudgetExceeded,
        p.Decisions.Select(d => new AtomicReviewDecisionDto(d.CriterionId, Finite(d.Priority), d.Recommended,
            d.Mandatory, d.Reason)).ToArray());

    private static AtomicVerificationDto Verification(AtomicDocumentResponse r, HashSet<string> evidence) => new(
        r.VerificationStatus, r.BudgetExhausted, r.VerificationInvocations, Finite(r.VerificationLatencyMs),
        r.VerificationContextMode, r.VerificationContextReason, r.VerificationFragmentIds.ToArray(),
        r.SelectedItems.Select(s => new AtomicSelectionDto(s.ItemId, Finite(s.Priority), s.Reason)).ToArray(),
        r.AgreedItemIds.ToArray(), r.DisputedItemIds.ToArray(), r.UnselectedItemIds.ToArray(),
        r.InitialJudgments.Select(j => Judgment(j, evidence)).ToArray(),
        r.VerifierJudgments.Select(j => Judgment(j, evidence)).ToArray());

    private static AtomicModelCallDto ModelCall(AtomicPromptCall c)
    {
        var d = c.Diagnostics;
        return new(c.Prompt, c.PromptSha256, d.RequestedModel, d.Model, d.Provider, d.FinishReason,
            d.Requests, d.HttpStatus, d.TransportComparable, d.HasPromptTokens ? d.PromptTokens : null,
            d.HasCompletionTokens ? d.CompletionTokens : null, d.HasTotalTokens ? d.TotalTokens : null,
            d.HasCostUsd && double.IsFinite(d.CostUsd) && d.CostUsd >= 0 ? d.CostUsd : null,
            double.IsFinite(d.LatencyMs) && d.LatencyMs >= 0 ? d.LatencyMs : null);
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : throw Invalid();
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static bool IsHash(string text) => text.Length == 64 && text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static InvalidDataException Invalid() => new("Stored evaluation result is inconsistent.");

    [GeneratedRegex(@"(?<=\n\n)\[PDF page ([1-9][0-9]*)\](?=\n\n|\z)")]
    private static partial Regex PageMarkers();
}
