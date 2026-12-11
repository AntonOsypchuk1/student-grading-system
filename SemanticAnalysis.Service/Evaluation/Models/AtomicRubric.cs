using System.Security.Cryptography;
using System.Text.Json;

namespace SemanticAnalysis.Service.Evaluation.Models;

// A rubric is authored and approved before evaluating any submission.
// The hash identifies the exact content and ordering, not teacher approval.
public sealed class AtomicRubric
{
    public AtomicRubric(string assignmentId, string version, double maxScore,
        IReadOnlyList<AtomicRubricCriterion> criteria)
    {
        AssignmentId = assignmentId;
        Version = version;
        MaxScore = maxScore;
        Criteria = Array.AsReadOnly(criteria.ToArray());
        Validate();
        Sha256 = ComputeHash();
    }

    public string AssignmentId { get; }
    public string Version { get; }
    public double MaxScore { get; }
    public IReadOnlyList<AtomicRubricCriterion> Criteria { get; }
    public string Sha256 { get; }

    private void Validate()
    {
        if (string.IsNullOrWhiteSpace(AssignmentId) || string.IsNullOrWhiteSpace(Version) ||
            !IsPositive(MaxScore) || Criteria.Count == 0)
        {
            throw new ArgumentException("A rubric requires an assignment, version, positive scale and criteria.");
        }

        var criterionIds = new HashSet<string>(StringComparer.Ordinal);
        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var criterion in Criteria)
        {
            if (criterion is null || string.IsNullOrWhiteSpace(criterion.Id) ||
                !criterionIds.Add(criterion.Id) || !IsPositive(criterion.MaxScore) ||
                !IsPositive(criterion.Weight) || criterion.Items.Count == 0)
            {
                throw new ArgumentException("Criteria require unique IDs, positive scales/weights and scoring items.");
            }

            foreach (var item in criterion.Items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Id) || !itemIds.Add(item.Id) ||
                    !IsPositive(item.Points) || string.IsNullOrWhiteSpace(item.Requirement) ||
                    string.IsNullOrWhiteSpace(item.EvidenceRule) ||
                    (item.DistinctEvidenceGroup is not null && string.IsNullOrWhiteSpace(item.DistinctEvidenceGroup)) ||
                    (item.DeterministicCheck is not null && item.DeterministicCheck != "routeros-forward-shadowing-v1"))
                {
                    throw new ArgumentException("Scoring items require globally unique IDs, positive points, explicit requirements/evidence rules and a recognized optional deterministic check.");
                }
            }

            double points = criterion.Items.Sum(item => item.Points);
            if (!double.IsFinite(points) || Math.Abs(points / criterion.MaxScore - 1) > 1e-9)
            {
                throw new ArgumentException($"Item points must sum to the maximum for criterion '{criterion.Id}'.");
            }
        }

        if (!double.IsFinite(Criteria.Sum(criterion => criterion.Weight)))
        {
            throw new ArgumentException("Total criterion weight must be finite.");
        }
    }

    private string ComputeHash()
    {
        // Fixed schema and property order; list order is deliberately significant.
        var canonical = new
        {
            schema = "atomic-rubric-v2",
            assignmentId = AssignmentId,
            version = Version,
            maxScore = MaxScore,
            criteria = Criteria.Select(c => new
            {
                id = c.Id,
                maxScore = c.MaxScore,
                weight = c.Weight,
                items = c.Items.Select(i => new
                {
                    id = i.Id,
                    points = i.Points,
                    requirement = i.Requirement,
                    evidenceRule = i.EvidenceRule,
                    critical = i.Critical,
                    distinctEvidenceGroup = i.DistinctEvidenceGroup,
                    deterministicCheck = i.DeterministicCheck
                })
            })
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)))
            .ToLowerInvariant();
    }

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;
}
