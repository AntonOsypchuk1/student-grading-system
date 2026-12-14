using System.Text.Json.Serialization;

namespace SGS.Application.DTOs;

// This is the teacher-facing authoring contract, not a model response or a reference grade.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AtomicRubricDefinition(
    string Question,
    double MaxScore,
    IReadOnlyList<AtomicCriterionDefinition> Criteria);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AtomicCriterionDefinition(
    string Id,
    string Title,
    double MaxScore,
    double Weight,
    IReadOnlyList<AtomicItemDefinition> Items);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AtomicItemDefinition(
    string Id,
    double Points,
    string Requirement,
    string EvidenceRule,
    bool Critical = false,
    string? DistinctEvidenceGroup = null,
    string? DeterministicCheck = null);

public sealed record AtomicRubricVersionSummaryDto(
    Guid Id,
    Guid AssignmentId,
    Guid PublishedByUserId,
    DateTime PublishedAtUtc,
    string DefinitionFormat,
    string DefinitionSha256);

public sealed record AtomicRubricVersionDto(
    Guid Id,
    Guid AssignmentId,
    Guid PublishedByUserId,
    DateTime PublishedAtUtc,
    string DefinitionFormat,
    string DefinitionSha256,
    AtomicRubricDefinition Definition);
