using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Grpc.Core;
using SemanticAnalysis.Service.Protos;
using SGS.Experiments.Configuration;
using SGS.Experiments.Datasets;
using SGS.Experiments.Execution;
using SGS.Experiments.Mappings;
using SGS.Experiments.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Serialization;
using SGS.Evidence;
using SGS.Grading;
using SGS.SemanticAnalysis.Client;

namespace SGS.Experiments.Comparisons;

// The runner orchestrates RPCs and reports results; all atomic scoring remains in the service.
public static class AtomicGradingComparison
{
    private const string InitialMethod = "llm-atomic-v2";
    private const string FullVerifiedMethod = "adaptive-verified-v2";
    private const string CompactVerifiedMethod = "adaptive-verified-compact-v1";
    private sealed record Input(BenchmarkCase Case, PreparedCase Submission, PageComparisonInput Text, AtomicRubricInput Rubric);
    private sealed record Pair(EvaluationAttempt Baseline, EvaluationAttempt Initial, EvaluationAttempt Verified,
        JsonElement? AtomicResponse, double? AtomicRpcLatencyMs, bool Comparable);

    public static async Task<int> RunAsync(ExperimentSettings settings, CancellationToken token)
    {
        string verifiedMethod = settings.CompactVerificationContext ? CompactVerifiedMethod : FullVerifiedMethod;
        if (string.IsNullOrWhiteSpace(settings.Revision))
        {
            throw new ArgumentException("Set Experiment__Revision to the actual code revision before running the comparison.");
        }

        if (string.IsNullOrWhiteSpace(settings.ModelLabel) || string.IsNullOrWhiteSpace(settings.ModelProvider) ||
            settings.ModelMaxTokens <= 0 || settings.Repetitions != 1)
        {
            throw new ArgumentException("Controlled atomic comparison requires a model, provider, positive output budget and one repetition.");
        }

        if (!ExperimentGrpcClient.TryValidateEndpoint(settings.ServiceUrl, out var uri))
        {
            throw new ArgumentException("Use HTTPS or HTTP on loopback for the semantic service.");
        }

        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(settings.OutputDirectory,
            "Atomic comparison output directory must be empty.");

        byte[] preparedBytes = await File.ReadAllBytesAsync(settings.PreparedPath, token);
        var prepared = JsonSerializer.Deserialize<PreparedDataset>(preparedBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Missing frozen prepared dataset.");
        byte[] manifestBytes = await File.ReadAllBytesAsync(settings.DatasetPath, token);
        var manifest = JsonSerializer.Deserialize<BenchmarkDataset>(manifestBytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Missing original rubric manifest.");
        DatasetPreparer.Validate(manifest);
        if (prepared.ManifestSha256 != DatasetPreparer.Sha256(manifestBytes) ||
            JsonSerializer.Serialize(manifest, BenchmarkJson.Lines) != JsonSerializer.Serialize(prepared.Dataset, BenchmarkJson.Lines))
        {
            throw new InvalidDataException("Prepared dataset and original manifest differ.");
        }

        byte[] rubricsBytes = await File.ReadAllBytesAsync(settings.AtomicRubricPath, token);
        using var rubricsJson = JsonDocument.Parse(rubricsBytes);
        var rubrics = rubricsJson.RootElement.EnumerateArray()
            .Select(r => JsonParser.Default.Parse<AtomicRubricInput>(r.GetRawText())).ToDictionary(r => r.AssignmentId, StringComparer.Ordinal);
        var submissions = prepared.Submissions.ToDictionary(s => s.CaseId, StringComparer.Ordinal);
        var ids = manifest.Cases.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        if (!ids.SetEquals(rubrics.Keys) || !ids.SetEquals(submissions.Keys))
        {
            throw new InvalidDataException("Frozen submissions and atomic rubric assignments must match the original cases.");
        }

        var inputs = new List<Input>();
        foreach (var c in manifest.Cases)
        {
            token.ThrowIfCancellationRequested();
            var rubric = rubrics[c.Id];
            ValidateRubric(c, rubric);
            var sub = submissions[c.Id];
            int pages = sub.Sources.Select(s => s.PageNumber ?? 0).DefaultIfEmpty().Max();
            var text = PageInputComparison.BuildTextInput(sub, pages, structuredEvidence: true);
            if (pages <= 0 || text.Failure is not null || text.Text.Length > 100_000 || string.IsNullOrWhiteSpace(text.Text) ||
                sub.SourceSha256.Length != 64 || !sub.SourceSha256.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException($"{c.Id}: invalid frozen page-text input or provenance.");
            }

            inputs.Add(new(c, sub, text, rubric));
        }

        // Validate the complete frozen dataset above, then restrict only the executed cases.
        // Preserve the original baseline/atomic ordering for a single-case replay.
        int firstCaseIndex = 0;
        if (settings.AtomicCaseId is not null)
        {
            firstCaseIndex = inputs.FindIndex(i => string.Equals(i.Case.Id, settings.AtomicCaseId, StringComparison.Ordinal));
            if (firstCaseIndex < 0)
            {
                throw new ArgumentException($"Unknown atomic case ID: {settings.AtomicCaseId}.");
            }

            inputs = [inputs[firstCaseIndex]];
        }

        int planned = checked(3 * inputs.Count);
        if (settings.MaxModelRequests < planned)
        {
            throw new ArgumentException($"Set Experiment__MaxModelRequests to at least {planned} to authorize the planned HTTP request budget.");
        }

        Console.WriteLine($"Preflight passed: {inputs.Count} frozen documents, at most {planned} model HTTP requests.");
        string output = settings.OutputDirectory;
        Directory.CreateDirectory(output);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "run.json"), new
        {
            datasetId = manifest.Id, datasetVersion = manifest.Version, settings.Revision,
            manifestSha256 = prepared.ManifestSha256, preparedSha256 = DatasetPreparer.Sha256(preparedBytes),
            atomicRubricFileSha256 = DatasetPreparer.Sha256(rubricsBytes),
            model = settings.ModelLabel, provider = settings.ModelProvider,
            language = settings.Language,
            maxTokens = settings.ModelMaxTokens, temperature = ControlledModelParameters.GetTemperature(settings.ModelLabel),
            settings.Repetitions, settings.TimeoutSeconds,
            settings.DelayBetweenRequestsMs, plannedMaximumHttpRequests = planned, authorizedMaximumHttpRequests = settings.MaxModelRequests,
            baselinePromptSha256 = DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(PageInputContract.LocalizePrompt(PageInputContract.StructuredPrompt, settings.Language))),
            evidenceFormat = StructuredEvidenceFormat.Profile,
            methods = new[] { GradingStrategies.PageEvidence, InitialMethod, verifiedMethod },
            settings.CompactVerificationContext,
            extractionReused = true, referencePolicy = "provisional-or-as-labeled", startedUtc = DateTimeOffset.UtcNow,
            cases = inputs.Select(i => new { caseId = i.Case.Id, i.Submission.SourceSha256, i.Submission.Status,
                rubricVersion = i.Rubric.Version, i.Text.PageCount, contextSha256 = ContextHash(i.Text.Text),
                characters = i.Text.Text.Length, documentUtf8Bytes = Encoding.UTF8.GetByteCount(i.Text.Text),
                fragmentCount = EvidenceFragmentCatalog.Create(i.Text.Text).Count,
                items = i.Rubric.Criteria.Sum(c => c.Items.Count) })
        }, token, createDirectory: false);

        using var client = new ExperimentGrpcClient(uri, settings.ApiKey!, settings.TimeoutSeconds, settings.Language);
        var baselineRunner = new ExperimentRunner((request, cancellationToken) =>
        {
            request.ExpectedModel = settings.ModelLabel;
            request.ExpectedProvider = settings.ModelProvider;
            request.ExpectedMaxTokens = settings.ModelMaxTokens;
            return client.EvaluateDocumentAsync(request, cancellationToken);
        });
        var pairs = new List<Pair>();
        int rpcCount = 0;
        async Task DelayAsync()
        {
            if (rpcCount++ > 0 && settings.DelayBetweenRequestsMs > 0)
            {
                await Task.Delay(settings.DelayBetweenRequestsMs, token);
            }
        }
        await using (var writer = ExperimentArtifactWriter.CreateJsonLines(Path.Combine(output, "results.jsonl")))
        {
            for (int index = 0; index < inputs.Count; index++)
            {
                var input = inputs[index];
                token.ThrowIfCancellationRequested();
                EvaluationAttempt baseline;
                (AtomicDocumentResponse? Response, double LatencyMs, string? Failure) atomic;
                if ((firstCaseIndex + index) % 2 == 0)
                {
                    baseline = await BaselineAsync(input);
                    atomic = await AtomicAsync(input);
                }
                else
                {
                    atomic = await AtomicAsync(input);
                    baseline = await BaselineAsync(input);
                }
                var initial = ToAttempt(input, atomic.Response?.Initial, InitialMethod, atomic.Failure);
                var verified = ToAttempt(input, atomic.Response?.Verified, verifiedMethod, atomic.Failure);
                var response = atomic.Response;
                var initialCall = response?.ModelCalls.FirstOrDefault(c => c.Prompt == "EvaluateAtomicRubric")?.Diagnostics;
                var verifierCall = response?.ModelCalls.FirstOrDefault(c => c.Prompt is "VerifyAtomicRubric" or "VerifyAtomicRubricCompact")?.Diagnostics;
                var baseCall = BaselineCall(baseline);
                bool contextMatches = response is not null && response.ContextSha256 == ContextHash(input.Text.Text) &&
                                      response.RubricSha256.Length == 64 && response.RubricSha256.All(Uri.IsHexDigit);
                if (response is not null && !contextMatches)
                {
                    initial = Invalid(initial, "Atomic context or rubric identity mismatch.");
                    verified = Invalid(verified, "Atomic context or rubric identity mismatch.");
                }
                bool comparable = contextMatches && baseline.Status == AttemptStatus.Scored && initial.Status == AttemptStatus.Scored &&
                                  verified.Status == AttemptStatus.Scored && SameRoute(baseCall, initialCall) &&
                                  response!.ModelCalls.Count(c => c.Prompt == "EvaluateAtomicRubric") == 1 &&
                                  response.ModelCalls.Count == (response.VerificationStatus == "skipped" ? 1 : 2) &&
                                  (response!.VerificationStatus is "completed" or "skipped") &&
                                  (response.VerificationStatus == "skipped" ? verifierCall is null && response.VerificationInvocations == 0
                                      : response.VerificationInvocations == 1 && SameRoute(baseCall, verifierCall));
                var pair = new Pair(baseline, initial, verified, response is null ? null : ToJson(response), atomic.LatencyMs, comparable);
                pairs.Add(pair);
                await ExperimentArtifactWriter.WriteJsonLineAsync(writer, pair, token);
                Console.WriteLine($"{input.Case.Id}: E0={baseline.Score}, E1={initial.Score}, E2={verified.Score}; comparable={comparable}");
            }
        }
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "summary.json"), Summarize(pairs), token, createDirectory: false);
        await WriteReviewAsync(Path.Combine(output, "atomic-review.csv"), pairs, token);
        return pairs.All(p => p.Baseline.Status == AttemptStatus.Scored && p.Initial.Status == AttemptStatus.Scored &&
            p.Verified.Status == AttemptStatus.Scored && p.Comparable) ? 0 : 2;

        async Task<EvaluationAttempt> BaselineAsync(Input i)
        {
            await DelayAsync();
            return await baselineRunner.EvaluatePageInputAsync(i.Case, i.Submission, i.Text, 1, token);
        }
        async Task<(AtomicDocumentResponse?, double, string?)> AtomicAsync(Input i)
        {
            await DelayAsync();
            var watch = Stopwatch.StartNew();
            try
            {
                var request = AtomicGradingRequestBuilder.Create(i.Case.Question, i.Text.Text, i.Rubric,
                    i.Submission.Status == SGS.DocumentProcessing.Models.ExtractionStatus.Partial,
                    settings.ModelLabel, settings.ModelProvider, settings.ModelMaxTokens,
                    verify: true, compactVerificationContext: settings.CompactVerificationContext);
                var response = await client.EvaluateAtomicDocumentAsync(request, token);
                return (response, watch.Elapsed.TotalMilliseconds, null);
            }
            catch (RpcException ex) when (!token.IsCancellationRequested)
            { return (null, watch.Elapsed.TotalMilliseconds, ex.StatusCode.ToString()); }
            catch (RpcException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        }
    }

    public static void ValidateRubric(BenchmarkCase original, AtomicRubricInput rubric)
    {
        if (rubric.AssignmentId != original.Id || string.IsNullOrWhiteSpace(rubric.Version) || rubric.MaxScore != original.MaxScore ||
            rubric.Criteria.Count != original.Criteria.Count || rubric.Criteria.Count > 50 ||
            rubric.Criteria.Sum(c => c.Items.Count) > 100 || rubric.Criteria.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != rubric.Criteria.Count)
        {
            throw new InvalidDataException($"{original.Id}: atomic rubric does not match original scale or criteria.");
        }

        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in rubric.Criteria)
        {
            var expected = original.Criteria.SingleOrDefault(x => x.Id == c.Id);
            if (expected is null || c.MaxScore != expected.MaxScore || c.Weight != expected.Weight || c.Items.Count == 0 ||
                c.Items.Any(i => string.IsNullOrWhiteSpace(i.Id) || !itemIds.Add(i.Id) || !double.IsFinite(i.Points) || i.Points <= 0 ||
                    string.IsNullOrWhiteSpace(i.Requirement) || string.IsNullOrWhiteSpace(i.EvidenceRule) ||
                    (i.DistinctEvidenceGroup.Length > 0 && string.IsNullOrWhiteSpace(i.DistinctEvidenceGroup)) ||
                    i.DeterministicCheck is not ("" or "routeros-forward-shadowing-v1")) ||
                Math.Abs(c.Items.Sum(i => i.Points) / c.MaxScore - 1) > 1e-9)
            {
                throw new InvalidDataException($"{original.Id}/{c.Id}: invalid atomic scoring units or weights.");
            }
        }
    }

    private static EvaluationAttempt ToAttempt(Input input, AtomicPassResult? pass, string method, string? rpcFailure)
    {
        var c = input.Case;
        var attempt = new EvaluationAttempt(c.Id, c.WorkType, c.Reference.Kind, 1,
            pass is null ? AttemptStatus.RpcFailure : AttemptStatus.NoScore, input.Submission.Status,
            c.MaxScore, c.Reference.Score, null, true, pass?.RiskIndicator, pass?.LatencyMs, method,
            rpcFailure ?? pass?.Failure, null, CriterionComparisonBuilder.Build(c, [])) { PageCount = input.Text.PageCount, InputMode = PageInputContract.SgsText };
        if (pass is null || !pass.HasCandidateScore)
        {
            return attempt;
        }

        if (pass.MethodVersion != method || pass.MaxScore != c.MaxScore || !pass.RequiresTeacherReview ||
            !double.IsFinite(pass.CandidateScore) || pass.CandidateScore < 0 || pass.CandidateScore > c.MaxScore ||
            !double.IsFinite(pass.RiskIndicator) || pass.RiskIndicator is < 0 or > 1 ||
            !double.IsFinite(pass.UnresolvedCredit) || pass.UnresolvedCredit < 0 || !double.IsFinite(pass.ConditionalUpperScore) ||
            Math.Abs(pass.CandidateScore + pass.UnresolvedCredit - pass.ConditionalUpperScore) > 1e-8 || pass.ConditionalUpperScore > c.MaxScore + 1e-8 ||
            pass.Criteria.Count != c.Criteria.Count || !pass.Criteria.Select(r => r.Id).ToHashSet(StringComparer.Ordinal).SetEquals(c.Criteria.Select(x => x.Id)) ||
            pass.Criteria.Any(r => !double.IsFinite(r.ConfirmedPoints) || r.ConfirmedPoints < 0 || r.ConfirmedPoints > r.MaxScore + 1e-8 ||
                                   r.MaxScore != c.Criteria.Single(x => x.Id == r.Id).MaxScore))
        {
            return Invalid(attempt, "Invalid atomic pass score or criterion contract.");
        }

        return attempt with { Status = AttemptStatus.Scored, Score = pass.CandidateScore,
            CriterionComparisons = CriterionComparisonBuilder.Build(c, pass.Criteria.Select(r => (r.Id, Math.Clamp(r.ConfirmedPoints / r.MaxScore, 0, 1)))) };
    }

    private static EvaluationAttempt Invalid(EvaluationAttempt attempt, string reason) => attempt with
    { Status = AttemptStatus.InvalidResponse, Score = null, Failure = reason,
        CriterionComparisons = attempt.CriterionComparisons?.Select(c => c with { Score = null }).ToArray() };
    private static JsonElement ToJson(IMessage message)
    { using var json = JsonDocument.Parse(JsonFormatter.Default.Format(message)); return json.RootElement.Clone(); }
    private static string ContextHash(string text) => DatasetPreparer.Sha256(Encoding.UTF8.GetBytes(text));
    private static ModelCallDiagnostics? BaselineCall(EvaluationAttempt a) => a.Response is { } raw
        ? JsonParser.Default.Parse<EvaluateDocumentResponse>(raw.GetRawText()).ModelCall : null;
    private static AtomicDocumentResponse? AtomicResponse(Pair p) => p.AtomicResponse is { } raw
        ? JsonParser.Default.Parse<AtomicDocumentResponse>(raw.GetRawText()) : null;
    private static bool SameRoute(ModelCallDiagnostics? a, ModelCallDiagnostics? b) =>
        a?.TransportComparable == true && b?.TransportComparable == true && a.Requests == 1 && b.Requests == 1 &&
        a.HttpStatus == 200 && b.HttpStatus == 200 && a.FinishReason == "stop" && b.FinishReason == "stop" &&
        a.Model == b.Model && string.Equals(a.Provider, b.Provider, StringComparison.OrdinalIgnoreCase);

    private static object Summarize(IReadOnlyList<Pair> pairs)
    {
        var atomic = pairs.Select(AtomicResponse).ToArray();
        var initialCalls = atomic.SelectMany(r => r?.ModelCalls.Where(c => c.Prompt == "EvaluateAtomicRubric") ?? []).Select(c => c.Diagnostics).ToArray();
        var verifyCalls = atomic.SelectMany(r => r?.ModelCalls.Where(c => c.Prompt is "VerifyAtomicRubric" or "VerifyAtomicRubricCompact") ?? []).Select(c => c.Diagnostics).ToArray();
        var baselineCalls = pairs.Select(p => BaselineCall(p.Baseline)).OfType<ModelCallDiagnostics>().ToArray();
        var matched = pairs.Where(p => p.Comparable).ToArray();
        return new
        {
            cases = pairs.Count, comparablePairs = matched.Length,
            metrics = new { e0 = ExperimentMetrics.Calculate(pairs.Select(p => p.Baseline).ToArray()),
                e1 = ExperimentMetrics.Calculate(pairs.Select(p => p.Initial).ToArray()), e2 = ExperimentMetrics.Calculate(pairs.Select(p => p.Verified).ToArray()) },
            pairedMetrics = new { e0 = ExperimentMetrics.Calculate(matched.Select(p => p.Baseline).ToArray()),
                e1 = ExperimentMetrics.Calculate(matched.Select(p => p.Initial).ToArray()), e2 = ExperimentMetrics.Calculate(matched.Select(p => p.Verified).ToArray()) },
            usage = new { e0 = Usage(baselineCalls), e1 = Usage(initialCalls), verificationIncrement = Usage(verifyCalls),
                e2Cumulative = Usage(initialCalls.Concat(verifyCalls)), actualRun = Usage(baselineCalls.Concat(initialCalls).Concat(verifyCalls)),
                baselineResponsesWithoutTelemetry = pairs.Count - baselineCalls.Length, atomicRpcResponsesMissing = atomic.Count(r => r is null),
                atomicResponsesWithoutInitialTelemetry = atomic.Count(r => r is not null && !r.ModelCalls.Any(c => c.Prompt == "EvaluateAtomicRubric")) },
            verification = new { compact = atomic.Count(r => r?.VerificationContextMode == "compact"),
                full = atomic.Count(r => r?.VerificationContextMode == "full"), completed = atomic.Count(r => r?.VerificationStatus == "completed"), failed = atomic.Count(r => r?.VerificationStatus == "failed"),
                skipped = atomic.Count(r => r?.VerificationStatus == "skipped"), selected = atomic.Sum(r => r?.SelectedItems.Count ?? 0),
                disputed = atomic.Sum(r => r?.DisputedItemIds.Count ?? 0), budgetExhausted = atomic.Count(r => r?.BudgetExhausted == true) },
            timing = new { baselineRpcMs = pairs.Sum(p => p.Baseline.LatencyMs ?? 0), pairedAtomicRpcMs = pairs.Sum(p => p.AtomicRpcLatencyMs ?? 0),
                initialServicePhaseMs = atomic.Sum(r => r?.Initial?.LatencyMs ?? 0), verificationServicePhaseMs = atomic.Sum(r => r?.VerificationLatencyMs ?? 0) },
            pairs = pairs.Select(p => new { p.Baseline.CaseId, p.Baseline.ReferenceScore, e0 = p.Baseline.Score, e1 = p.Initial.Score,
                e2 = p.Verified.Score, p.Comparable, e1Status = p.Initial.Status, e2Status = p.Verified.Status })
        };
    }

    private static object Usage(IEnumerable<ModelCallDiagnostics> entries)
    {
        var calls = entries.Where(c => c.Requests > 0).ToArray();
        return new { requests = calls.Sum(c => c.Requests), inputTokens = calls.Any(c => c.HasPromptTokens) ? (long?)calls.Where(c => c.HasPromptTokens).Sum(c => (long)c.PromptTokens) : null,
            inputTokenRecords = calls.Count(c => c.HasPromptTokens), outputTokens = calls.Any(c => c.HasCompletionTokens) ? (long?)calls.Where(c => c.HasCompletionTokens).Sum(c => (long)c.CompletionTokens) : null,
            outputTokenRecords = calls.Count(c => c.HasCompletionTokens), costUsd = calls.Any(c => c.HasCostUsd) ? (double?)calls.Where(c => c.HasCostUsd).Sum(c => c.CostUsd) : null,
            costRecords = calls.Count(c => c.HasCostUsd) };
    }

    private static async Task WriteReviewAsync(string path, IReadOnlyList<Pair> pairs, CancellationToken token)
    {
        await using var writer = ExperimentArtifactWriter.CreateCsv(path);
        await writer.WriteLineAsync("caseId,criterionId,itemId,phase,state,effectiveState,effectiveCredit,evidenceIds,explanation,uncertainty,issue,humanState,humanNote".AsMemory(), token);
        foreach (var pair in pairs)
        {
            var response = AtomicResponse(pair);
            if (response is null)
            {
                continue;
            }

            foreach (var pass in new[] { response.Initial, response.Verified }.Where(p => p is not null))
            foreach (var criterion in pass.Criteria)
            foreach (var item in criterion.Items)
            {
                string[] cells = [pair.Initial.CaseId, criterion.Id, item.Judgment.ItemId, pass.MethodVersion, item.Judgment.State,
                    item.EffectiveState, item.EffectiveCredit.ToString("G", System.Globalization.CultureInfo.InvariantCulture),
                    string.Join(";", item.Judgment.EvidenceIds), item.Judgment.Explanation,
                    item.Uncertainty.ToString("G", System.Globalization.CultureInfo.InvariantCulture), item.Issue, "", ""];
                await ExperimentArtifactWriter.WriteCsvRowAsync(writer, cells, token);
            }
        }
    }
}
