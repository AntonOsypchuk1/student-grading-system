using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SemanticAnalysis.Service.Protos;
using SGS.Application.DTOs;
using SGS.Domain.Entities;

namespace SGS.Application.Services.Grading;

/// <summary>Validates, freezes and maps a teacher-authored rubric. Does not grade a submission.</summary>
public static class AtomicRubricDefinitionCodec
{
    public const int MaxDefinitionBytes = 256 * 1024;
    private const int MaxCriteria = 50;
    private const int MaxItems = 100;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static AtomicRubricVersion CreateVersion(Guid assignmentId, Guid teacherUserId,
        AtomicRubricDefinition definition, Guid? publicationId = null)
    {
        if (assignmentId == Guid.Empty || teacherUserId == Guid.Empty)
        {
            throw new ArgumentException("Assignment and publishing teacher are required.");
        }

        Validate(definition);
        string json = JsonSerializer.Serialize(definition, JsonOptions);
        if (Encoding.UTF8.GetByteCount(json) > MaxDefinitionBytes)
        {
            throw new ArgumentException("The rubric definition exceeds the storage limit.");
        }

        return new AtomicRubricVersion(assignmentId, teacherUserId, json, Hash(json), publicationId);
    }

    public static AtomicRubricDefinition Read(AtomicRubricVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (version.DefinitionFormat != AtomicRubricVersion.CurrentDefinitionFormat ||
            Encoding.UTF8.GetByteCount(version.DefinitionJson) > MaxDefinitionBytes ||
            !string.Equals(version.DefinitionSha256, Hash(version.DefinitionJson), StringComparison.Ordinal))
        {
            throw new InvalidDataException("Stored rubric definition failed its format or integrity check.");
        }

        var definition = JsonSerializer.Deserialize<AtomicRubricDefinition>(version.DefinitionJson, JsonOptions)
            ?? throw new InvalidDataException("Stored rubric definition is missing.");
        Validate(definition);
        return definition;
    }

    // The service computes its own canonical atomic-rubric-v2 fingerprint. The stored definition
    // hash is intentionally separate: it also covers the question and teacher-facing titles.
    public static AtomicRubricInput ToGrpc(AtomicRubricVersion version)
    {
        var definition = Read(version);
        var rubric = new AtomicRubricInput
        {
            AssignmentId = version.AssignmentId.ToString("D"),
            Version = version.Id.ToString("D"),
            MaxScore = definition.MaxScore
        };
        foreach (var criterion in definition.Criteria)
        {
            var input = new AtomicCriterionInput
            {
                Id = criterion.Id,
                MaxScore = criterion.MaxScore,
                Weight = criterion.Weight
            };
            foreach (var item in criterion.Items)
            {
                input.Items.Add(new AtomicItemInput
                {
                    Id = item.Id,
                    Points = item.Points,
                    Requirement = item.Requirement,
                    EvidenceRule = item.EvidenceRule,
                    Critical = item.Critical,
                    DistinctEvidenceGroup = item.DistinctEvidenceGroup ?? string.Empty,
                    DeterministicCheck = item.DeterministicCheck ?? string.Empty
                });
            }

            rubric.Criteria.Add(input);
        }

        return rubric;
    }

    private static void Validate(AtomicRubricDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!ValidText(definition.Question, 10_000) || !Positive(definition.MaxScore) ||
            definition.Criteria is null || definition.Criteria.Count is < 1 or > MaxCriteria)
        {
            throw new ArgumentException("A rubric requires a question, positive scale and 1–50 criteria.");
        }

        var criterionIds = new HashSet<string>(StringComparer.Ordinal);
        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        double totalWeight = 0;
        int itemCount = 0;
        foreach (var criterion in definition.Criteria)
        {
            if (criterion is null || !ValidText(criterion.Id, 128) || !criterionIds.Add(criterion.Id) ||
                !ValidText(criterion.Title, 200) || !Positive(criterion.MaxScore) || !Positive(criterion.Weight) ||
                criterion.Items is null || criterion.Items.Count is < 1 or > MaxItems)
            {
                throw new ArgumentException("Criteria require unique IDs, titles, positive scales/weights and scoring items.");
            }

            itemCount += criterion.Items.Count;
            if (itemCount > MaxItems)
            {
                throw new ArgumentException("A rubric may contain at most 100 scoring items.");
            }

            double points = 0;
            foreach (var item in criterion.Items)
            {
                if (item is null || !ValidText(item.Id, 128) || !itemIds.Add(item.Id) || !Positive(item.Points) ||
                    !ValidText(item.Requirement, 4000) || !ValidText(item.EvidenceRule, 4000) ||
                    (item.DistinctEvidenceGroup is not null && !ValidText(item.DistinctEvidenceGroup, 128)) ||
                    (item.DeterministicCheck is not null && item.DeterministicCheck != "routeros-forward-shadowing-v1"))
                {
                    throw new ArgumentException("Items require globally unique IDs, positive points, explicit requirements/evidence rules and an approved optional deterministic check.");
                }

                points += item.Points;
            }

            if (!double.IsFinite(points) || Math.Abs(points / criterion.MaxScore - 1) > 1e-9)
            {
                throw new ArgumentException("Item points must sum to their criterion maximum.");
            }

            totalWeight += criterion.Weight;
        }

        if (!double.IsFinite(totalWeight))
        {
            throw new ArgumentException("Total criterion weight must be finite.");
        }
    }

    private static bool ValidText(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !value.Contains('\0');

    private static bool Positive(double value) => double.IsFinite(value) && value > 0;

    private static string Hash(string json) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
}
