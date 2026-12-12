using SemanticAnalysis.Service.Protos;
using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Datasets;
using SGS.Experiments.Execution;
using SGS.Experiments.Models;
using SGS.Experiments.Reporting;
using SGS.Experiments.Retrieval;
using SGS.Grading;

namespace SGS.ServicesTests.Documents;

public sealed class EvidenceRetrievalTests
{
    private const string Pipeline = "llm-only-v1";
    private static readonly BenchmarkCase Rubric = new("case", WorkType.Laboratory, "Explain the lab.", 10,
        [new("ospf", "OSPF adjacency", 10, 1, [new("neighbors", ["neighbor", "full"], true)])],
        new(ReferenceKind.Synthetic, 5, "Synthetic fixture only."), SubmissionText: "Fixture");

    private static PreparedCase Submission(ExtractionStatus status = ExtractionStatus.Complete)
    {
        var sources = new DocumentSource[]
        {
            new("p1", 1, "OSPF neighbor configured.", SourceExtractionStatus.Extracted),
            new("ocr-p2", 2, "Adjacency state: FULL.", SourceExtractionStatus.Extracted) { ImageId = "img-2" },
            new("p3", 3, "Other unrelated material about a separate subject and its details.", SourceExtractionStatus.Extracted)
        };
        string[] sections = new[] { "Configuration", "Verification", "Appendix" };
        var chunks = sources.Select((s, i) => new DocumentChunk($"c{i + 1}", "doc", s.Text, sections[i],
            new Utf8TokenEstimator().Estimate(s.Text), [new($"b{i}", s.SourceId, s.PageNumber, 0, s.Text.Length)])).ToArray();
        var blocks = sources.Select((source, i) => new DocumentBlock($"b{i}",
            source.ImageId is null ? DocumentContentKind.Paragraph : DocumentContentKind.OcrText,
            source.Text, sections[i], source.SourceId, 0)).ToArray();
        return new("case", "hash", string.Join("\n\n", sources.Select(s => s.Text)), status, [], sources, chunks,
            Blocks: blocks);
    }

    private static PreparedDataset Dataset(PreparedCase submission, BenchmarkCase? rubric = null) =>
        new(new("retrieval-fixture", "1", [rubric ?? Rubric]), "manifest", "ocr", "eng", [submission]);

    private static EvaluateDocumentResponse Response(double score, string? quote = null)
    {
        var response = new EvaluateDocumentResponse { Score = score, MaxScore = 10, MethodVersion = Pipeline };
        var evidence = new GradingEvidence { Source = "llm-rubric-v1", NormalizedScore = score / 10, Explanation = "fixture" };
        if (quote is not null)
        {
            evidence.Quotes.Add(quote);
        }

        response.Criteria.Add(new HybridCriterionResult { Id = "ospf", NormalizedScore = score / 10, Evidence = { evidence } });
        return response;
    }

    [Fact]
    public void Retrieves_evidence_across_sections_and_preserves_ocr_location()
    {
        var submission = Submission();
        var context = EvidenceContextSelector.Create("lexical-section-v1", 2)!.Select(Rubric, submission);
        Assert.Equal(new[] { "c1", "c2" }, context.Trace.ContextChunkIds);
        Assert.Equal("lexical-section-v1", context.Trace.EffectiveMode);
        Assert.DoesNotContain("unrelated", context.Text!);
        Assert.True(context.Trace.ContextEstimatedTokens < context.Trace.FullTextEstimatedTokens);
        var citation = Assert.Single(EvidenceSourceResolver.Resolve("FULL", context.Chunks, submission.Sources));
        Assert.Equal("ocr-p2", citation.SourceId);
        Assert.Equal(2, citation.PageNumber);
        Assert.Equal("Verification", citation.SectionPath);
        Assert.Equal("img-2", citation.ImageId);
        Assert.Equal(EvidenceSourceKind.OcrText, citation.SourceKind);
        Assert.Equal("FULL", submission.Sources[1].Text.Substring(citation.StartOffset, citation.Length));
        Assert.Empty(EvidenceSourceResolver.Resolve("invented quote", context.Chunks, submission.Sources));
    }

    [Fact]
    public void Lexical_rank_is_deterministic_and_does_not_reward_keyword_repetition()
    {
        var submission = Submission();
        var query = new EvidenceQuery("q", "OSPF", []);
        var retriever = new LexicalEvidenceRetriever();
        var chunks = new[] { submission.Chunks[0] with { Text = "OSPF is not configured." },
            submission.Chunks[1] with { Text = "OSPF OSPF OSPF" } };
        var result = retriever.Retrieve(chunks, query, 2);
        Assert.Equal(result.Chunks[0].Relevance, result.Chunks[1].Relevance);
        Assert.Equal("c1", result.Chunks[0].Chunk.ChunkId);
        Assert.Equal("c1", Assert.Single(retriever.Retrieve(chunks, query, 1).Chunks).Chunk.ChunkId);
    }

    [Fact]
    public void Unicode_and_section_terms_are_supported()
    {
        var chunk = Submission().Chunks[0] with { Text = "Стан суміжності", SectionPath = "Маршрутизація" };
        var retriever = new LexicalEvidenceRetriever();
        var result = retriever.Retrieve([chunk], new("uk", "МАРШРУТИЗАЦІЯ", ["суміжності"]), 1);
        Assert.Equal(RetrievalStatus.Found, result.Status);
        Assert.Equal("c1", Assert.Single(result.Chunks).Chunk.ChunkId);
    }

    [Fact]
    public void Miss_is_distinct_from_extraction_failure_and_falls_back_to_original_text()
    {
        var submission = Submission();
        var rubric = Rubric with { Criteria = [new("unmatched", "абсолютно інше", 10, 1, [new("x", ["невідомо"])])] };
        var selector = EvidenceContextSelector.Create("lexical-section-v1", 1)!;
        var context = selector.Select(rubric, submission);
        Assert.Equal(RetrievalStatus.NotFound, Assert.Single(context.Trace.Criteria).Status);
        Assert.Equal("criterion_retrieval_miss", context.Trace.FallbackReason);
        Assert.Equal(submission.Text, context.Text);
        Assert.Equal("full-document-v1", context.Trace.EffectiveMode);
        var unreadable = selector.Select(rubric, submission with { Status = ExtractionStatus.Unreadable });
        Assert.Null(unreadable.Text);
        Assert.Equal(RetrievalStatus.NotExtracted, Assert.Single(unreadable.Trace.Criteria).Status);
    }

    [Fact]
    public void Invalid_source_span_cannot_reach_grading()
    {
        var submission = Submission();
        var broken = submission.Chunks[0] with { Sources = [submission.Chunks[0].Sources[0] with { StartOffset = 1 }] };
        submission = submission with { Chunks = [broken, .. submission.Chunks.Skip(1)] };
        var context = EvidenceContextSelector.Create("lexical-section-v1", 2)!.Select(Rubric, submission);
        Assert.Null(context.Text);
        Assert.Equal(RetrievalStatus.InvalidSources, Assert.Single(context.Trace.Criteria).Status);
    }

    [Fact]
    public void Offline_recall_separates_ranking_from_effective_context()
    {
        var submission = Submission();
        var annotations = new PassageAnnotations("snapshot", "Synthetic passage fixture", [new("case", "ospf",
            [new("p1", 0, submission.Sources[0].Text.Length, submission.Sources[0].Text),
             new("ocr-p2", 0, submission.Sources[1].Text.Length, submission.Sources[1].Text)])]);
        var report = RetrievalBenchmark.Run(Dataset(submission), annotations, "snapshot", "labels", 1);
        Assert.Equal(2, report.Rows.Count);
        var full = report.Rows.Single(r => r.Mode == "full-document-v1");
        var lexical = report.Rows.Single(r => r.Mode == "lexical-section-v1");
        Assert.Equal(1d, full.RankedRecall);
        Assert.Equal(.5, lexical.RankedRecall);
        Assert.Equal(.5, lexical.EffectiveRecall);
        Assert.Equal(lexical.RankedChunks, lexical.ValidRankedChunks);
        Assert.Throws<InvalidDataException>(() => RetrievalBenchmark.Run(Dataset(submission), annotations, "other", "labels", 1));
    }

    [Fact]
    public async Task Restricted_and_partial_zeros_are_provisional_predictions()
    {
        foreach ((string mode, var status) in new[] { ("lexical-section-v1", ExtractionStatus.Complete),
                     ("full-document-v1", ExtractionStatus.Partial) })
        {
            var runner = new ExperimentRunner((_, _) => Task.FromResult(Response(0)), EvidenceContextSelector.Create(mode, 2));
            var results = new List<EvaluationAttempt>();
            await foreach (var result in runner.RunAsync(Dataset(Submission(status)), Pipeline, 1))
            {
                results.Add(result);
            }

            var attempt = Assert.Single(results);
            Assert.Equal(AttemptStatus.Scored, attempt.Status);
            Assert.Equal(0d, attempt.Score!.Value);
            Assert.True(attempt.RequiresReview);
            Assert.Equal("ospf", Assert.Single(attempt.UncertainZeroCriterionIds));
            Assert.Equal(0d, ExperimentMetrics.Calculate(results).First().AutomaticCoverage);
            Assert.Equal(1, attempt.Retrieval!.RpcCalls);
        }
    }

    [Fact]
    public async Task Complete_full_document_can_receive_a_genuine_zero()
    {
        var runner = new ExperimentRunner((_, _) => Task.FromResult(Response(0)),
            EvidenceContextSelector.Create("full-document-v1", 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission()), Pipeline, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.Equal(AttemptStatus.Scored, attempt.Status);
        Assert.Equal(0d, attempt.Score!.Value);
        Assert.Empty(attempt.UncertainZeroCriterionIds);
        Assert.False(attempt.RequiresReview);
    }

    [Fact]
    public async Task Mixed_valid_and_uncertain_zero_scores_are_retained_for_review()
    {
        var rubric = Rubric with
        {
            MaxScore = 20,
            Criteria = [Rubric.Criteria[0], Rubric.Criteria[0] with { Id = "reset" }],
            Reference = new(ReferenceKind.Synthetic, 10, "Synthetic fixture only.")
        };
        var response = Response(10, "OSPF");
        response.MaxScore = 20;
        response.Criteria.Add(new HybridCriterionResult
        {
            Id = "reset",
            NormalizedScore = 0,
            Evidence = { new GradingEvidence { Source = "llm-rubric-v1", NormalizedScore = 0 } }
        });
        var runner = new ExperimentRunner((_, _) => Task.FromResult(response),
            EvidenceContextSelector.Create("full-document-v1", 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission(ExtractionStatus.Partial), rubric), Pipeline, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.Equal(AttemptStatus.Scored, attempt.Status);
        Assert.Equal(10d, attempt.Score!.Value);
        Assert.True(attempt.RequiresReview);
        Assert.Equal("reset", Assert.Single(attempt.UncertainZeroCriterionIds));
        Assert.Equal(0d, ExperimentMetrics.Calculate(results).First().AutomaticCoverage);
    }

    [Fact]
    public async Task Missing_model_grade_still_abstains()
    {
        var response = new EvaluateDocumentResponse { MaxScore = 10, MethodVersion = Pipeline };
        var runner = new ExperimentRunner((_, _) => Task.FromResult(response),
            EvidenceContextSelector.Create("full-document-v1", 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission(ExtractionStatus.Partial)), Pipeline, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.Equal(AttemptStatus.NoScore, attempt.Status);
        Assert.Null(attempt.Score);
        Assert.True(attempt.RequiresReview);
        Assert.Empty(attempt.UncertainZeroCriterionIds);
    }

    [Fact]
    public async Task Live_runner_sends_reduced_text_but_retains_original_and_resolved_citations()
    {
        var submission = Submission();
        var runner = new ExperimentRunner((request, _) =>
        {
            Assert.DoesNotContain("unrelated", request.DocumentText);
            Assert.Equal(Rubric.Question, request.Question);
            Assert.Equal("ospf", Assert.Single(request.Criteria).Id);
            return Task.FromResult(Response(5, "FULL"));
        }, EvidenceContextSelector.Create("lexical-section-v1", 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(submission), Pipeline, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.Equal(AttemptStatus.Scored, attempt.Status);
        Assert.True(attempt.RequiresReview);
        Assert.Equal("ocr-p2", Assert.Single(Assert.Single(attempt.Retrieval!.Quotes!).Citations).SourceId);
        Assert.Contains("unrelated", submission.Text);
    }

    [Fact]
    public async Task Unreadable_submission_does_not_call_service()
    {
        var runner = new ExperimentRunner((_, _) => throw new InvalidOperationException("Must not call service"),
            EvidenceContextSelector.Create("lexical-section-v1", 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission(ExtractionStatus.Unreadable)), Pipeline, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.Equal(AttemptStatus.ExtractionUnavailable, attempt.Status);
        Assert.Null(attempt.Score);
        Assert.Equal(0, attempt.Retrieval!.RpcCalls);
    }

    [Fact]
    public void Multi_criterion_context_is_a_union_not_an_intersection()
    {
        var rubric = Rubric with { Criteria = [
            new("configuration", "OSPF", 5, 1, [new("a", ["configured"])]),
            new("verification", "Adjacency", 5, 1, [new("b", ["FULL"])])] };
        var submission = Submission();
        var context = EvidenceContextSelector.Create("lexical-section-v1", 1)!.Select(rubric, submission);
        Assert.Equal(new[] { "c1", "c2" }, context.Trace.ContextChunkIds);
        Assert.Equal("c1", Assert.Single(context.Trace.Criteria[0].RankedChunkIds));
        Assert.Equal("c2", Assert.Single(context.Trace.Criteria[1].RankedChunkIds));
    }

    [Fact]
    public void Offline_retrieval_miss_does_not_become_a_ranking_success_after_fallback()
    {
        var submission = Submission();
        var rubric = Rubric with { Criteria = [new("ospf", "neighborlessparaphrase", 10, 1,
            [new("concept", ["unmatchedterm"])])] };
        var annotations = new PassageAnnotations("snapshot", "Synthetic passage fixture", [new("case", "ospf",
            [new("p1", 0, submission.Sources[0].Text.Length, submission.Sources[0].Text)])]);
        var report = RetrievalBenchmark.Run(Dataset(submission, rubric), annotations, "snapshot", "labels", 1);
        var lexical = report.Rows.Single(r => r.Mode == "lexical-section-v1");
        Assert.Equal(RetrievalStatus.NotFound, lexical.Status);
        Assert.Equal(0d, lexical.RankedRecall);
        Assert.Equal(1d, lexical.EffectiveRecall);
    }

    [Fact]
    public async Task Unresolved_quote_is_reported_and_requires_review()
    {
        var runner = new ExperimentRunner((_, _) => Task.FromResult(Response(5, "fabricated quote")),
            EvidenceContextSelector.Create("full-document-v1", 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission()), Pipeline, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.True(attempt.RequiresReview);
        Assert.Empty(Assert.Single(attempt.Retrieval!.Quotes!).Citations);
        var summary = RetrievalRunSummary.Calculate(results);
        Assert.Equal(1, summary.Quotes);
        Assert.Equal(0, summary.ResolvedQuotes);
        Assert.Equal(0d, summary.CitationValidity!.Value);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("unknown")]
    [InlineData("mismatched")]
    public async Task Grounded_response_must_reference_the_actual_context(string scenario)
    {
        var runner = new ExperimentRunner((request, _) =>
        {
            var fragment = EvidenceFragmentCatalog.Create(request.DocumentText)[0];
            var response = Response(5, scenario == "mismatched" ? "fabricated text" : fragment.Text);
            response.MethodVersion = GradingStrategies.EvidenceGrounded;
            var evidence = response.Criteria[0].Evidence[0];
            evidence.Source = GradingStrategies.EvidenceGroundedSource;
            evidence.EvidenceIds.Add(scenario == "unknown" ? "E9999" : fragment.Id);
            return Task.FromResult(response);
        }, EvidenceContextSelector.Create("lexical-section-v1", 2));

        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission()), GradingStrategies.EvidenceGrounded, 1))
        {
            results.Add(result);
        }

        var attempt = Assert.Single(results);
        Assert.Equal(scenario == "valid" ? AttemptStatus.Scored : AttemptStatus.InvalidResponse, attempt.Status);
        Assert.True(attempt.RequiresReview);
        if (scenario == "valid")
        {
            Assert.NotEmpty(Assert.Single(attempt.Retrieval!.Quotes!).Citations);
        }
        else
        {
            Assert.Null(attempt.Score);
        }
    }

    [Fact]
    public void Frozen_block_validation_rejects_tampered_full_text_and_block_ids()
    {
        var submission = Submission();
        var selector = EvidenceContextSelector.Create(EvidenceRetrievalModes.Lexical, 2)!;

        Assert.Null(selector.Select(Rubric, submission with { Blocks = null }).Text);
        var changedText = submission with { Text = submission.Text + " Fabricated evidence." };
        Assert.Null(selector.Select(Rubric, changedText).Text);

        var chunk = submission.Chunks[0];
        var wrongBlock = chunk.Sources[0] with { BlockId = "unknown" };
        var changedChunk = chunk with { Sources = [wrongBlock] };
        var changedSubmission = submission with { Chunks = [changedChunk, .. submission.Chunks.Skip(1)] };
        Assert.Null(selector.Select(Rubric, changedSubmission).Text);
    }

    [Fact]
    public void Diagram_citations_identify_reconstruction_not_native_or_ocr_text()
    {
        var graph = new DiagramGraph([], [new DiagramEdge("n1", "n2", 0.9)]);
        string text = graph.ToEvidenceText();
        var source = new DocumentSource("diagram-img-1", 3, text, SourceExtractionStatus.Extracted)
        {
            Diagram = graph,
            ImageId = "img-1"
        };
        var chunk = new DocumentChunk("diagram-chunk", "doc", text, "Topology", 100,
            [new ChunkSourceSpan("diagram-img-1", source.SourceId, 3, 0, text.Length)]);
        var block = new DocumentBlock("diagram-img-1", DocumentContentKind.Diagram, text, "Topology", source.SourceId, 0);
        var resolver = new EvidenceSourceResolver([source], [block]);

        var citation = Assert.Single(resolver.Resolve("n1 --- n2", [chunk]));
        Assert.Equal(EvidenceSourceKind.DiagramReconstruction, citation.SourceKind);
        Assert.Equal("img-1", citation.ImageId);
        Assert.Equal(3, citation.PageNumber);
    }

    [Fact]
    public void Diagram_selection_preserves_warning_even_when_only_an_edge_matches()
    {
        var graph = new DiagramGraph([], [new DiagramEdge("n1", "n2", 0.9)]);
        string text = graph.ToEvidenceText();
        var source = new DocumentSource("diagram-img-1", 1, text, SourceExtractionStatus.Extracted)
        {
            Diagram = graph,
            ImageId = "img-1"
        };
        int edgeStart = text.IndexOf("n1 --- n2", StringComparison.Ordinal);
        var warningChunk = new DocumentChunk("warning", "doc", text[..edgeStart], "Topology", 50,
            [new ChunkSourceSpan("diagram-img-1", source.SourceId, 1, 0, edgeStart)]);
        var edgeChunk = new DocumentChunk("edge", "doc", text[edgeStart..], "Topology", 10,
            [new ChunkSourceSpan("diagram-img-1", source.SourceId, 1, edgeStart, text.Length - edgeStart)]);
        var original = Submission();
        var diagramBlock = new DocumentBlock("diagram-img-1", DocumentContentKind.Diagram, text, "Topology", source.SourceId, 0);
        var blocks = new[] { diagramBlock }.Concat(original.Blocks!).ToArray();
        var submission = original with
        {
            Text = string.Join("\n\n", blocks.Select(block => block.Text)),
            Blocks = blocks,
            Sources = [source, .. original.Sources],
            Chunks = [warningChunk, edgeChunk, .. original.Chunks]
        };
        var rubric = Rubric with { Criteria = [new("ospf", "n1 n2", 10, 1, [new("edge", ["n1"])])] };

        var context = EvidenceContextSelector.Create(EvidenceRetrievalModes.Lexical, 1)!.Select(rubric, submission);
        Assert.Equal("edge", Assert.Single(Assert.Single(context.Trace.Criteria).RankedChunkIds));
        Assert.Equal(new[] { "warning", "edge" }, context.Trace.ContextChunkIds);
        Assert.Equal(text, context.Text);
        Assert.Contains("do not prove configuration or connectivity", context.Text!);
    }

    [Fact]
    public void Overlapping_chunks_do_not_duplicate_canonical_text()
    {
        const string Text = "OSPF neighbor FULL";
        var source = new DocumentSource("p1", 1, Text, SourceExtractionStatus.Extracted);
        var block = new DocumentBlock("b0", DocumentContentKind.Paragraph, Text, "Verification", "p1", 0);
        var first = new DocumentChunk("first", "doc", Text[..13], "Verification", 5,
            [new ChunkSourceSpan("b0", "p1", 1, 0, 13)]);
        var second = new DocumentChunk("second", "doc", Text[5..], "Verification", 5,
            [new ChunkSourceSpan("b0", "p1", 1, 5, Text.Length - 5)]);
        var original = Submission();
        var appendix = original.Blocks![2];
        var submission = original with
        {
            Text = Text + "\n\n" + appendix.Text,
            Blocks = [block, appendix],
            Sources = [source, original.Sources[2]],
            Chunks = [first, second, original.Chunks[2]]
        };
        var context = EvidenceContextSelector.Create(EvidenceRetrievalModes.Lexical, 2)!.Select(Rubric, submission);
        Assert.Equal(Text, context.Text);
    }

    [Fact]
    public async Task Provisional_criterion_labels_are_preserved_but_not_sent_to_model()
    {
        var rubric = Rubric with
        {
            Reference = new ReferenceGrade(ReferenceKind.Provisional, 5, "Researcher label",
                [new CriterionReference("ospf", 5, "Provisional criterion", [2])])
        };
        var runner = new ExperimentRunner((request, _) =>
        {
            Assert.Equal("Explain the lab.", request.Question);
            Assert.DoesNotContain("Provisional criterion", request.DocumentText);
            return Task.FromResult(Response(5, "FULL"));
        }, EvidenceContextSelector.Create(EvidenceRetrievalModes.FullDocument, 2));
        var results = new List<EvaluationAttempt>();
        await foreach (var result in runner.RunAsync(Dataset(Submission(), rubric), Pipeline, 1))
        {
            results.Add(result);
        }
        var attempt = Assert.Single(results);
        Assert.Equal(ReferenceKind.Provisional, attempt.ReferenceKind);
        var comparison = Assert.Single(attempt.CriterionComparisons!);
        Assert.Equal(5d, comparison.ReferenceScore);
        Assert.Equal(5d, comparison.Score!.Value);
    }


    [Fact]
    public void Retrieval_works_with_all_three_profiles_derived_from_one_snapshot()
    {
        var original = Submission(ExtractionStatus.Partial);
        var graph = new DiagramGraph([], [new DiagramEdge("n1", "n2", 0.9)]);
        string diagramText = graph.ToEvidenceText();
        var source = new DocumentSource("diagram-img-3", 3, diagramText, SourceExtractionStatus.Extracted)
        {
            Diagram = graph,
            ImageId = "img-3"
        };
        var diagramBlock = new DocumentBlock("diagram-img-3", DocumentContentKind.Diagram,
            diagramText, "Topology", source.SourceId, 0);
        var diagramChunk = new DocumentChunk("diagram", "doc", diagramText, "Topology", 100,
            [new ChunkSourceSpan(diagramBlock.BlockId, source.SourceId, 3, 0, diagramText.Length)]);
        var fullSubmission = original with
        {
            Text = original.Text + "\n\n" + diagramText,
            Sources = [.. original.Sources, source],
            Blocks = [.. original.Blocks!, diagramBlock],
            Chunks = [.. original.Chunks, diagramChunk]
        };
        var full = Dataset(fullSubmission) with
        {
            Chunking = new ChunkingOptions(),
            DiagramRecognitionProfile = DiagramGraph.Profile
        };
        var (native, ocr) = EvidenceAblation.Derive(full);
        var selector = EvidenceContextSelector.Create(EvidenceRetrievalModes.FullDocument, 4)!;

        var nativeContext = selector.Select(Rubric, Assert.Single(native.Submissions));
        var ocrContext = selector.Select(Rubric, Assert.Single(ocr.Submissions));
        var fullContext = selector.Select(Rubric, fullSubmission);

        Assert.NotNull(nativeContext.Text);
        Assert.NotNull(ocrContext.Text);
        Assert.NotNull(fullContext.Text);
        Assert.DoesNotContain("Adjacency state: FULL", nativeContext.Text!);
        Assert.Contains("Adjacency state: FULL", ocrContext.Text!);
        Assert.DoesNotContain("flowchart LR", ocrContext.Text!);
        Assert.Contains("flowchart LR", fullContext.Text!);
    }

}
