using SemanticAnalysis.Service.Evaluation.Abstractions;
using SemanticAnalysis.Service.Evaluation.Models;
using SemanticAnalysis.Service.Prompts.Abstractions;
using SemanticAnalysis.Service.Prompts.Models;
using SGS.Evidence;
using SGS.Grading;

namespace SemanticAnalysis.Service.Evaluation.Providers;

public sealed class GroundedRubricEvidenceProvider(
    IStructuredPromptRunner prompts,
    ILogger<GroundedRubricEvidenceProvider>? logger = null) : IGradingEvidenceProvider
{
    public string Source => GradingStrategies.EvidenceGroundedSource;

    public async Task<EvidenceBatch> CollectAsync(EvaluationRequest request, CancellationToken cancellationToken)
    {
        var fragments = EvidenceFragmentCatalog.Create(request.DocumentText)
            .ToDictionary(fragment => fragment.Id, fragment => fragment.Text, StringComparer.Ordinal);
        if (fragments.Count == 0)
        {
            throw new InvalidDataException("No evidence fragments available.");
        }

        logger?.LogInformation("Grounded rubric: {Fragments} fragments, {Criteria} criteria.",
            fragments.Count, request.Criteria.Count);
        var output = await EvaluateAsync(request.Criteria, []);
        var (items, issues) = Validate(request.Criteria, output.Value, fragments, output.HadRetry);
        if (issues.Count == 0)
        {
            return new(Source, items);
        }

        // Preserve valid rows. Untrustworthy response structure yields no valid rows and repairs all criteria.
        var validIds = items.Select(item => item.CriterionId).ToHashSet(StringComparer.Ordinal);
        var failedCriteria = request.Criteria.Where(criterion => !validIds.Contains(criterion.Id)).ToArray();
        logger?.LogWarning("Grounded evidence rejected: {Issues}. Repairing {Count}/{Total} criteria.",
            string.Join("; ", issues), failedCriteria.Length, request.Criteria.Count);

        cancellationToken.ThrowIfCancellationRequested();
        var repaired = await EvaluateAsync(failedCriteria, issues);
        var (repairedItems, repairIssues) = Validate(failedCriteria, repaired.Value, fragments, hadRetry: true);
        if (repairIssues.Count != 0)
        {
            throw new InvalidDataException("Grounded evidence failed validation after repair: " + string.Join("; ", repairIssues));
        }

        var merged = items.Concat(repairedItems).ToDictionary(item => item.CriterionId, StringComparer.Ordinal);
        return new(Source, request.Criteria.Select(criterion => merged[criterion.Id]).ToArray());

        Task<PromptOutput<GroundedRubricResponse>> EvaluateAsync(IReadOnlyList<RubricCriterion> criteria,
            IReadOnlyList<string> validationIssues) => prompts.RunAsync<GroundedRubricResponse>("EvaluateGroundedRubric", new
        {
            request.Question,
            Criteria = criteria.Select(criterion => new { criterion.Id, criterion.Description, criterion.MaxScore }),
            EvidenceFragments = fragments,
            ValidationIssues = validationIssues
        }, cancellationToken);
    }

    private (List<Evidence> Items, List<string> Issues) Validate(IReadOnlyList<RubricCriterion> criteria,
        GroundedRubricResponse? response, IReadOnlyDictionary<string, string> fragments, bool hadRetry)
    {
        var items = new List<Evidence>();
        var issues = new List<string>();
        var rows = response?.Criteria;
        if (rows is null)
        {
            return (items, ["missing_criterion_set"]);
        }

        if (rows.Any(row => row is null))
        {
            return (items, ["null_criterion"]);
        }

        if (rows.Any(row => !criteria.Any(criterion => criterion.Id == row.Id)))
        {
            return (items, ["unknown_criterion"]);
        }

        foreach (var criterion in criteria)
        {
            var matches = rows.Where(row => row.Id == criterion.Id).ToArray();
            if (matches.Length != 1)
            {
                issues.Add($"{(matches.Length == 0 ? "missing_criterion" : "duplicate_criterion")}:{criterion.Id}");
                continue;
            }

            var row = matches[0];
            int initialIssueCount = issues.Count;
            if (!double.IsFinite(row.Score) || row.Score < 0 || row.Score > criterion.MaxScore)
            {
                issues.Add($"invalid_score:{criterion.Id}");
            }

            if (string.IsNullOrWhiteSpace(row.Explanation))
            {
                issues.Add($"missing_explanation:{criterion.Id}");
            }

            var quotes = new List<string>();
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            if (row.EvidenceIds is null || (row.Score > 0 && row.EvidenceIds.Count == 0))
            {
                issues.Add($"missing_evidence_ids:{criterion.Id}");
            }
            else
            {
                for (int index = 0; index < row.EvidenceIds.Count; index++)
                {
                    string id = row.EvidenceIds[index];
                    if (string.IsNullOrWhiteSpace(id) || !fragments.TryGetValue(id, out string? text))
                    {
                        issues.Add($"unknown_evidence_id:{criterion.Id}:{index}");
                    }
                    else if (!seenIds.Add(id))
                    {
                        issues.Add($"duplicate_evidence_id:{criterion.Id}:{index}");
                    }
                    else
                    {
                        quotes.Add(text);
                    }
                }
            }

            if (issues.Count == initialIssueCount)
            {
                items.Add(new Evidence(criterion.Id, Source, row.Score / criterion.MaxScore, quotes, [], row.Explanation, hadRetry)
                {
                    EvidenceIds = row.EvidenceIds!.ToArray()
                });
            }
        }
        return (items, issues);
    }
}

public sealed class GroundedRubricResponse
{
    public required List<GroundedRubricRow> Criteria { get; init; }
}

public sealed class GroundedRubricRow
{
    public required string Id { get; init; }
    public required double Score { get; init; }
    public required string Explanation { get; init; }
    public required List<string> EvidenceIds { get; init; }
}
