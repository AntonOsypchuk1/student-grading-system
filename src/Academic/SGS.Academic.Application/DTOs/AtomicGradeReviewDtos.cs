using System.Text.Json.Serialization;

namespace SGS.Application.DTOs;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record FinalizeAtomicEvaluationCommand(IReadOnlyList<AtomicReviewItemCommand> Decisions,
    string? Note = null, bool Manual = false);

// AwardCredit supports older clients. New clients send document-scale points, including explicit zero.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AtomicReviewItemCommand(string ItemId, bool? AwardCredit = null, string? Note = null,
    double? Points = null);

public sealed record AtomicReviewedItemDto(string CriterionId, string ItemId, string? AiEffectiveState,
    bool AwardCredit, double ItemPoints, double ApprovedWeightedCredit, string? Note);

public sealed record AtomicGradeReviewDto(Guid Id, Guid JobId, Guid GradeId, Guid ReviewedByUserId,
    DateTime PublishedAtUtc, double? CandidateScore, double ApprovedScore, double MaxScore, int PublishedGrade,
    IReadOnlyList<AtomicReviewedItemDto> Decisions, string? Note);
