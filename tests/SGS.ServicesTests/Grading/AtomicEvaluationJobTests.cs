using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SemanticAnalysis.Service.Protos;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;
using SGS.DbContext.Data;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.Domain.Entities;
using SGS.Domain.Enums;
using SGS.SemanticAnalysis.Client;

namespace SGS.ServicesTests.Grading;

public sealed class AtomicEvaluationJobTests : IAsyncLifetime
{
    private readonly DbContextOptions<AppDbContext> _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly AppDbContext _db;

    public AtomicEvaluationJobTests()
    {
        _db = new AppDbContext(_dbOptions);
    }
    private readonly AtomicEvaluationOptions _options = new()
    {
        Enabled = true, Model = "test-model", Provider = "test-provider", MaxTokens = 8192, ReviewBudget = 3
    };
    private readonly Mock<IDocumentProcessingClient> _documents = new(MockBehavior.Strict);
    private readonly Mock<ISemanticAnalysisClient> _semantic = new(MockBehavior.Strict);
    private readonly Guid _teacherId = Guid.NewGuid();
    private readonly Guid _studentId = Guid.NewGuid();
    private readonly Guid _assignmentId = Guid.NewGuid();
    private readonly Guid _documentId = Guid.NewGuid();
    private readonly string _storageId = new('a', 64);
    private AtomicRubricVersion _version = null!;
    private AtomicEvaluationJobService Service => new(_db, new TeacherAssignmentAccess(_db), _options);
    private AtomicEvaluationProcessor Processor => new(_db, new TeacherAssignmentAccess(_db),
        _documents.Object, _semantic.Object, _options);

    public async Task InitializeAsync()
    {
        var teacherUser = new User { Id = _teacherId, Login = "teacher", FullName = "Teacher",
            Email = "teacher@example.invalid", Role = UserRole.Teacher, PasswordHash = "unused" };
        var studentUser = new User { Id = _studentId, Login = "student", FullName = "Student",
            Email = "student@example.invalid", Role = UserRole.Student, PasswordHash = "unused" };
        var teacher = new Teacher { Id = Guid.NewGuid(), User = teacherUser, UserId = _teacherId };
        var group = new StudentsGroup { Id = Guid.NewGuid(), Name = "Test group", CreatedAt = DateTime.UtcNow };
        var course = new Course { Id = Guid.NewGuid(), Title = "Test course", Description = "Test", Teachers = [teacher] };
        var assignment = new Assignment { Id = _assignmentId, CourseId = course.Id,
            AssignmentGroups = [new AssignmentGroup { GroupId = group.Id }],
            Title = "Test assignment", Description = "Test", DueDate = DateTime.UtcNow.AddDays(1), MaxAttempts = 1 };
        _db.Users.AddRange(teacherUser, studentUser);
        _db.Teachers.Add(teacher);
        _db.StudentGroups.Add(group);
        _db.Courses.Add(course);
        _db.Assignments.Add(assignment);
        _db.Documents.Add(new SGS.Domain.Entities.Document { Id = _documentId, AssignmentId = _assignmentId,
            UserId = _studentId, AttemptNumber = 1, FileName = "work.pdf", FilePath = "dp-v1:" + _storageId,
            UploadedAt = DateTime.UtcNow });
        _version = AtomicRubricDefinitionCodec.CreateVersion(_assignmentId, _teacherId,
            new AtomicRubricDefinition("Explain the model", 100,
                [new AtomicCriterionDefinition("c1", "Model", 10, 1,
                    [new AtomicItemDefinition("i1", 10, "Show the model", "Cite evidence")])]));
        _db.AtomicRubricVersions.Add(_version);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task AdmissionRequiresAuthorizedTeacherAndExactRubricAndDoesNotDuplicateJobs()
    {
        var denied = await Service.EnqueueAsync(_studentId, _documentId, _version.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.NotFound, denied.Result);
        var unknown = await Service.EnqueueAsync(_teacherId, _documentId, Guid.NewGuid(), default);
        Assert.Equal(AtomicEvaluationAdmissionResult.NotFound, unknown.Result);
        var disabled = new AtomicEvaluationJobService(_db, new TeacherAssignmentAccess(_db), new AtomicEvaluationOptions());
        Assert.Equal(AtomicEvaluationAdmissionResult.Disabled,
            (await disabled.EnqueueAsync(_teacherId, _documentId, _version.Id, default)).Result);
        var first = await Service.EnqueueAsync(_teacherId, _documentId, _version.Id, default);
        var duplicate = await Service.EnqueueAsync(_teacherId, _documentId, _version.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Accepted, first.Result);
        Assert.Equal(AtomicEvaluationAdmissionResult.Existing, duplicate.Result);
        Assert.Equal(first.Job!.Id, duplicate.Job!.Id);
        Assert.Equal(AtomicEvaluationAdmissionResult.Conflict,
            (await Service.EnqueueAsync(_teacherId, _documentId, Guid.NewGuid(), default)).Result);
        Assert.Null(await Service.GetAsync(_studentId, first.Job.Id, default));
        Assert.Null(await Service.CancelAsync(_studentId, first.Job.Id, default));
        Assert.Equal("Cancelled", (await Service.CancelAsync(_teacherId, first.Job.Id, default))!.Status);
        Assert.Equal(AtomicEvaluationAdmissionResult.Existing,
            (await Service.EnqueueAsync(_teacherId, _documentId, _version.Id, default)).Result);
        Assert.Single(await _db.AtomicEvaluationJobs.ToListAsync());
        _documents.VerifyNoOtherCalls();
        _semantic.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExecutesOnlyAtomicRpcWithExactEvidenceAndPartialStatusAndKeepsWireArtifacts()
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        AtomicDocumentRequest? captured = null;
        _documents.Setup(x => x.ExtractAsync(It.Is<ExtractDocumentRequest>(r =>
            r.StorageId == _storageId && r.Mode == DocumentExtractionMode.Ocr), It.IsAny<CallOptions>()))
            .ReturnsAsync(snapshot);
        var response = Response(snapshot.ContextSha256);
        _semantic.Setup(x => x.EvaluateAtomicDocumentAsync(It.IsAny<AtomicDocumentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AtomicDocumentRequest request, CancellationToken _) =>
            {
                captured = request.Clone();
                return response;
            });

        var outcome = await Processor.ExecuteAsync(job.Id, default);
        Assert.Equal(AtomicEvaluationStatus.ReviewRequired, outcome.Status);
        Assert.NotNull(captured);
        Assert.Equal("Explain the model", captured.Question);
        Assert.Equal(snapshot.CanonicalText, captured.DocumentText);
        Assert.Equal(_version.Id.ToString("D"), captured.Rubric.Version);
        Assert.Equal(_assignmentId.ToString("D"), captured.Rubric.AssignmentId);
        Assert.True(captured.PartialExtraction && captured.Verify && captured.CompactVerificationContext);
        Assert.Equal(_options.Model, captured.ExpectedModel);
        Assert.Equal(_options.Provider, captured.ExpectedProvider);
        Assert.Equal(8192, captured.ExpectedMaxTokens);
        Assert.True(captured.HasCriterionReviewBudget);
        Assert.Equal(3u, captured.CriterionReviewBudget);
        Assert.Equal(response, AtomicDocumentResponse.Parser.ParseFrom(outcome.ResponsePayload!));
        _db.ChangeTracker.Clear();
        var saved = await _db.AtomicEvaluationJobs.SingleAsync(j => j.Id == job.Id);
        Assert.Equal(snapshot, ExtractionSnapshot.Parser.ParseFrom(saved.ExtractionPayload!));
        saved.Finish(outcome.Status, outcome.FailureCode, outcome.ResponsePayload);
        await _db.SaveChangesAsync();
        Assert.Empty(await _db.Grades.ToListAsync());
        _documents.Verify(x => x.ExtractAsync(It.IsAny<ExtractDocumentRequest>(), It.IsAny<CallOptions>()), Times.Once);
        _semantic.Verify(x => x.EvaluateAtomicDocumentAsync(It.IsAny<AtomicDocumentRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        _documents.VerifyNoOtherCalls();
        _semantic.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(true, "extraction_unavailable")]
    [InlineData(false, "extraction_context_mismatch")]
    public async Task UnusableOrInconsistentExtractionNeverMakesModelCalls(bool unreadable, string failure)
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        if (unreadable)
        {
            snapshot.Status = DocumentExtractionStatus.Unreadable;
            snapshot.Failure = "No usable evidence";
            snapshot.CanonicalText = "";
            snapshot.ClearContextSha256();
        }
        else
        {
            snapshot.ContextSha256 = new string('f', 64);
        }

        _documents.Setup(x => x.ExtractAsync(It.IsAny<ExtractDocumentRequest>(), It.IsAny<CallOptions>())).ReturnsAsync(snapshot);
        var result = await Processor.ExecuteAsync(job.Id, default);
        Assert.Equal(unreadable ? AtomicEvaluationStatus.NoScore : AtomicEvaluationStatus.Failed, result.Status);
        Assert.Equal(failure, result.FailureCode);
        Assert.Null(result.ResponsePayload);
        _semantic.VerifyNoOtherCalls();
        Assert.Empty(await _db.Grades.ToListAsync());
    }

    [Fact]
    public async Task ResponseWithoutCandidateIsAnAbstentionAndNeverZeroGrade()
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        _documents.Setup(x => x.ExtractAsync(It.IsAny<ExtractDocumentRequest>(), It.IsAny<CallOptions>())).ReturnsAsync(snapshot);
        var response = Response(snapshot.ContextSha256);
        response.Verified.ClearCandidateScore();
        _semantic.Setup(x => x.EvaluateAtomicDocumentAsync(It.IsAny<AtomicDocumentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
        var result = await Processor.ExecuteAsync(job.Id, default);
        Assert.Equal(AtomicEvaluationStatus.NoScore, result.Status);
        Assert.False(AtomicDocumentResponse.Parser.ParseFrom(result.ResponsePayload!).Verified.HasCandidateScore);
        Assert.Empty(await _db.Grades.ToListAsync());
    }

    [Fact]
    public async Task CancellationWinsOverResponseAndInterruptedJobsCannotRestart()
    {
        var job = await ClaimAsync();
        Assert.Equal("CancellationRequested", (await Service.CancelAsync(_teacherId, job.Id, default))!.Status);
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null, [1, 2]);
        Assert.Equal(AtomicEvaluationStatus.Cancelled, job.Status);
        Assert.Equal(new byte[] { 1, 2 }, job.ResponsePayload);
        Assert.Throws<InvalidOperationException>(() => job.Start());
        var interrupted = new AtomicEvaluationJob(Guid.NewGuid(), _assignmentId, _version.Id, _teacherId,
            _storageId, _options.Model, _options.Provider, 8192, 3);
        interrupted.Start();
        interrupted.Finish(AtomicEvaluationStatus.Interrupted, "host_interrupted_usage_unknown");
        Assert.Throws<InvalidOperationException>(() => interrupted.Start());
    }

    [Fact]
    public async Task WorkerRecoversInterruptedJobWithoutRepeatingPaidWork()
    {
        var job = await ClaimAsync();
        await using var services = BuildWorkerServices();
        using var worker = new AtomicEvaluationWorker(services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AtomicEvaluationWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await worker.StartAsync(timeout.Token);
        try
        {
            await WaitForStatusAsync(job.Id, AtomicEvaluationStatus.Interrupted, timeout.Token);
            _semantic.VerifyNoOtherCalls();
            _documents.VerifyNoOtherCalls();
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WorkerClaimsQueuedJobAndPersistsReviewRequiredResult()
    {
        var start = await Service.EnqueueAsync(_teacherId, _documentId, _version.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Accepted, start.Result);
        var snapshot = Snapshot();
        var response = Response(snapshot.ContextSha256);
        _documents.Setup(x => x.ExtractAsync(It.IsAny<ExtractDocumentRequest>(), It.IsAny<CallOptions>())).ReturnsAsync(snapshot);
        _semantic.Setup(x => x.EvaluateAtomicDocumentAsync(It.IsAny<AtomicDocumentRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(response);
        await using var services = BuildWorkerServices();
        using var worker = new AtomicEvaluationWorker(services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<AtomicEvaluationWorker>.Instance);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await worker.StartAsync(timeout.Token);
        try
        {
            await WaitForStatusAsync(start.Job!.Id, AtomicEvaluationStatus.ReviewRequired, timeout.Token);
            await using var db = new AppDbContext(_dbOptions);
            var saved = await db.AtomicEvaluationJobs.AsNoTracking().SingleAsync(j => j.Id == start.Job.Id, timeout.Token);
            Assert.Equal(response, AtomicDocumentResponse.Parser.ParseFrom(saved.ResponsePayload!));
            Assert.Equal(snapshot, ExtractionSnapshot.Parser.ParseFrom(saved.ExtractionPayload!));
            Assert.Empty(await db.Grades.ToListAsync(timeout.Token));
            _semantic.Verify(x => x.EvaluateAtomicDocumentAsync(It.IsAny<AtomicDocumentRequest>(), It.IsAny<CancellationToken>()), Times.Once);
            _semantic.VerifyNoOtherCalls();
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private AtomicEvaluationResultService Results => new(_db, Service,
        NullLogger<AtomicEvaluationResultService>.Instance);

    [Fact]
    public async Task ResultProjectionPreservesScoresEvidenceAndReviewWithoutProviderRawOutput()
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        snapshot.CanonicalText = "[SGS evidence v2]\n\n[PDF page 1]\n\nModel text.\n\n[PDF page 2]\n\nSecond page.";
        snapshot.PageCount = 2;
        snapshot.Sources.Add(new DocumentSource { SourceId = "page-1", PageNumber = 1 });
        snapshot.Sources.Add(new DocumentSource { SourceId = "page-2", PageNumber = 2 });
        snapshot.ContextSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.CanonicalText))).ToLowerInvariant();
        var response = Response(snapshot.ContextSha256);
        response.Fragments.Add(new AtomicFragment { Id = "E0001", Text = "Model text.",
            StartOffset = snapshot.CanonicalText.IndexOf("Model text.", StringComparison.Ordinal) });
        response.Fragments.Add(new AtomicFragment { Id = "E0002", Text = "Second page.",
            StartOffset = snapshot.CanonicalText.IndexOf("Second page.", StringComparison.Ordinal) });
        var item = response.Verified.Criteria[0].Items[0];
        item.Judgment.EvidenceIds.AddRange(["E0001", "E9999"]);
        item.Judgment.DistinctProof = new AtomicDistinctProof { EvidenceId = "E0001", Text = "Model text." };
        response.Verified.EvidenceRiskIndicator = 0.45;
        response.Verified.CriterionReviewPlan = new AtomicCriterionReviewPlan
        {
            PolicyVersion = "criterion-review-evidence-v3", RequestedBudget = 3, RecommendedCount = 1,
            Decisions = { new AtomicCriterionReviewDecision { CriterionId = "c1", Priority = 0.45,
                Recommended = true, Reason = "risk_priority" } }
        };
        response.ModelCalls[0].Diagnostics.RawOutput = "private-provider-payload";
        response.ModelCalls[0].Diagnostics.PromptTokens = 123;
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null, response.ToByteArray());
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        Assert.Null(await Results.GetAsync(_studentId, job.Id, default));
        Assert.Null(await Service.GetByDocumentAsync(_studentId, _documentId, default));
        Assert.Equal(job.Id, (await Service.GetByDocumentAsync(_teacherId, _documentId, default))!.Id);
        var result = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("available", result.Availability);
        Assert.Equal("ReviewRequired", result.Job.Status);
        Assert.Equal(_version.DefinitionSha256, result.Rubric!.DefinitionSha256);
        Assert.Equal(snapshot.ContextSha256, result.Extraction!.ContextSha256);
        Assert.Equal(100d, result.Verified!.CandidateScore);
        Assert.Equal(100d, result.Verified.ConditionalUpperScore);
        Assert.Equal(0d, result.Verified.UnresolvedCredit);
        Assert.Equal(0.45, result.Verified.EvidenceRiskIndicator!.Value);
        Assert.True(result.Verified.RequiresTeacherReview);
        Assert.Equal("c1", Assert.Single(result.Verified.ReviewPlan!.Decisions).CriterionId);
        Assert.Equal(new[] { 1 }, result.Evidence[0].PageNumbers);
        Assert.Equal(new[] { 2 }, result.Evidence[1].PageNumbers);
        var judgment = Assert.Single(Assert.Single(result.Verified.Criteria).Items).Judgment;
        Assert.Equal("E9999", Assert.Single(judgment.UnresolvedEvidenceIds));
        Assert.True(judgment.DistinctProof!.ReferenceResolved);
        Assert.Equal(123, Assert.Single(result.ModelCalls).PromptTokens);
        Assert.Null(result.ModelCalls[0].CostUsd);
        string json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.DoesNotContain("private-provider-payload", json);
        Assert.DoesNotContain("RawOutput", json);
        Assert.Empty(await _db.Grades.ToListAsync());
        _documents.VerifyNoOtherCalls();
        _semantic.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManualReviewDoesNotExposeCandidateEvenIfResponseIsRetained(bool cancelled)
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        var response = Response(snapshot.ContextSha256);
        if (cancelled)
        {
            job.RequestCancellation();
        }
        else
        {
            response.Verified.ClearCandidateScore();
        }
        job.Finish(cancelled ? AtomicEvaluationStatus.ReviewRequired : AtomicEvaluationStatus.NoScore,
            null, response.ToByteArray());
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var result = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("manual", result.Availability);
        Assert.NotNull(result.Rubric);
        Assert.Null(result.Initial);
        Assert.Null(result.Verified);
        Assert.Empty(result.Evidence);
        Assert.Equal(200, Assert.Single(result.ModelCalls).HttpStatus);
        Assert.NotNull(result.Extraction);
    }

    [Fact]
    public async Task TeacherCanPublishManualGradeAfterNoScoreWithoutInventingAiCredit()
    {
        var job = await ClaimAsync();
        var response = new AtomicDocumentResponse
        {
            ModelCalls =
            {
                new AtomicPromptCall
                {
                    Prompt = "EvaluateAtomicRubric",
                    Diagnostics = new ModelCallDiagnostics { HttpStatus = 404, RawOutput = "private provider response" }
                }
            }
        };
        job.Finish(AtomicEvaluationStatus.NoScore, "atomic_no_score", response.ToByteArray());
        await _db.SaveChangesAsync();

        var result = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("manual", result.Availability);
        Assert.Equal(404, Assert.Single(result.ModelCalls).HttpStatus);
        Assert.DoesNotContain("private provider response", System.Text.Json.JsonSerializer.Serialize(result));

        var item = Assert.Single(Assert.Single(result.Rubric!.Definition.Criteria).Items);
        var command = new FinalizeAtomicEvaluationCommand([new(item.Id, Points: 0)], Manual: true);
        Assert.Equal(AtomicReviewOutcome.Invalid, (await Reviews.FinalizeAsync(_teacherId, job.Id, command, default)).Outcome);
        command = command with { Decisions = [new(item.Id, Points: 0, Note: "The original PDF does not contain the required proof.")] };
        Assert.Equal(AtomicReviewOutcome.Conflict,
            (await Reviews.FinalizeAsync(_teacherId, job.Id, command with { Manual = false }, default)).Outcome);

        var outcome = await Reviews.FinalizeAsync(_teacherId, job.Id, command, default);
        Assert.Equal(AtomicReviewOutcome.Published, outcome.Outcome);
        Assert.Null(outcome.Review!.CandidateScore);
        Assert.Null(Assert.Single(outcome.Review.Decisions).AiEffectiveState);
        Assert.Null((await _db.Grades.SingleAsync()).GeneratedGrade);
        Assert.Equal(0, outcome.Review.PublishedGrade);

        var published = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("Finalized", published.Job.Status);
        Assert.Equal("manual", published.Availability);
        var student = await new StudentSubmissionService(_db).GetAsync(_studentId, job.DocumentId, default);
        Assert.Equal("published", student!.Submission.Status);
        Assert.Equal(0, student.Assessment!.PublishedGrade);
        _documents.VerifyNoOtherCalls();
        _semantic.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CorruptStoredResultFailsClosed(bool badFragment)
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        var response = Response(snapshot.ContextSha256);
        if (badFragment)
        {
            response.Fragments.Add(new AtomicFragment { Id = "E0001", Text = "not in context", StartOffset = 0 });
        }
        else
        {
            response.ContextSha256 = new string('f', 64);
        }
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null, response.ToByteArray());
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var result = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("integrity_error", result.Availability);
        Assert.Equal("stored_result_invalid", result.IntegrityFailureCode);
        Assert.Null(result.Verified);
        Assert.Empty(result.Evidence);
    }

    [Fact]
    public async Task RunningResultReturnsOnlyStatusBeforeReadingStoredArtifacts()
    {
        var job = await ClaimAsync();
        job.RecordExtraction("invalid", [255]);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var result = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("pending", result.Availability);
        Assert.Null(result.Extraction);
        Assert.Null(result.Verified);
        Assert.Empty(result.Evidence);
    }

    [Fact]
    public async Task ConservativeZeroCandidateRemainsDistinctFromNoScoreAndUnpagedEvidenceIsNotInvented()
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        var response = Response(snapshot.ContextSha256);
        response.VerificationStatus = "failed";
        response.Verified.CandidateScore = 0;
        response.Verified.UnresolvedCredit = 100;
        response.Verified.ConditionalUpperScore = 100;
        response.Verified.Criteria[0].ConfirmedPoints = 0;
        response.Verified.Criteria[0].UnresolvedPoints = 10;
        response.Verified.Criteria[0].Items[0].EffectiveCredit = 0;
        response.Fragments.Add(new AtomicFragment { Id = "E0001", Text = "Model text.",
            StartOffset = snapshot.CanonicalText.IndexOf("Model text.", StringComparison.Ordinal) });
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        job.Finish(AtomicEvaluationStatus.ReviewRequired, "verification_failed", response.ToByteArray());
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var result = Assert.IsType<AtomicEvaluationResultDto>(await Results.GetAsync(_teacherId, job.Id, default));
        Assert.Equal("available", result.Availability);
        Assert.Equal("verification_failed", result.Job.FailureCode);
        Assert.Equal("failed", result.Verification!.Status);
        Assert.Equal(0d, result.Verified!.CandidateScore);
        Assert.Equal(100d, result.Verified.ConditionalUpperScore);
        Assert.Equal(100d, result.Verified.UnresolvedCredit);
        Assert.Null(result.Verified.ReviewPlan);
        Assert.Empty(Assert.Single(result.Evidence).PageNumbers);
    }

    private AtomicGradeReviewService Reviews => new(_db, new TeacherAssignmentAccess(_db),
        NullLogger<AtomicGradeReviewService>.Instance);

    [Fact]
    public async Task TeacherFinalizationCalculatesWeightedGradeAndPreservesAiArtifacts()
    {
        // Different criterion scales and relative weights; never sum raw points as a grade.
        _version = AtomicRubricDefinitionCodec.CreateVersion(_assignmentId, _teacherId,
            new AtomicRubricDefinition("Review work", 12,
                [new AtomicCriterionDefinition("c1", "First", 4, 1,
                    [new AtomicItemDefinition("i1", 1, "First item", "Cite evidence"),
                     new AtomicItemDefinition("i2", 3, "Second item", "Cite evidence")]),
                 new AtomicCriterionDefinition("c2", "Second", 2, 3,
                    [new AtomicItemDefinition("i3", 2, "Third item", "Cite evidence")])]));
        _db.AtomicRubricVersions.Add(_version);
        await _db.SaveChangesAsync();
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        var response = Response(snapshot.ContextSha256);
        AtomicItemResult Item(string id, string state, double credit) => new()
        {
            Judgment = new AtomicItemJudgment { ItemId = id, State = state, Explanation = "Test judgment" },
            EffectiveState = state, EffectiveCredit = credit
        };
        foreach (var pass in new[] { response.Initial, response.Verified })
        {
            pass.MaxScore = 12;
            pass.CandidateScore = 3;
            pass.ConditionalUpperScore = 3;
            pass.Criteria.Clear();
            pass.Criteria.Add(new AtomicCriterionResult { Id = "c1", MaxScore = 4, ConfirmedPoints = 4,
                Items = { Item("i1", "Supported", 0.75), Item("i2", "Supported", 2.25) } });
            pass.Criteria.Add(new AtomicCriterionResult { Id = "c2", MaxScore = 2,
                Items = { Item("i3", "Contradicted", 9) } });
        }
        byte[] payload = response.ToByteArray();
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null, payload);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        var command = new FinalizeAtomicEvaluationCommand([
            new("i1", true), new("i2", false, "Required explanation missing in the original PDF."),
            new("i3", Points: 4.5, Note: "Partially confirmed in the original PDF despite the AI judgment.")],
            "Reviewed original submission.");
        Assert.Equal(AtomicReviewOutcome.NotFound, (await Reviews.FinalizeAsync(_studentId, job.Id, command, default)).Outcome);
        Assert.Null(await Reviews.GetAsync(_studentId, job.Id, default));
        foreach (var invalid in new AtomicReviewItemCommand[]
        {
            new("i3", Points: -1, Note: "Outside the scale."),
            new("i3", Points: 9.1, Note: "Outside the scale."),
            new("i3", Points: 4.5),
            new("i3", AwardCredit: true, Points: 4.5, Note: "Conflicting input.")
        })
        {
            var invalidCommand = command with { Decisions = [command.Decisions[0], command.Decisions[1], invalid] };
            Assert.Equal(AtomicReviewOutcome.Invalid, (await Reviews.FinalizeAsync(_teacherId, job.Id, invalidCommand, default)).Outcome);
        }

        Assert.Empty(await _db.Grades.ToListAsync());
        var result = await Reviews.FinalizeAsync(_teacherId, job.Id, command, default);
        Assert.Equal(AtomicReviewOutcome.Published, result.Outcome);
        var review = Assert.IsType<AtomicGradeReviewDto>(result.Review);
        Assert.Equal(3d, review.CandidateScore);
        Assert.Equal(5.25d, review.ApprovedScore);
        Assert.Equal(12d, review.MaxScore);
        Assert.Equal(44, review.PublishedGrade);
        Assert.Equal(_teacherId, review.ReviewedByUserId);
        Assert.Equal(0d, review.Decisions.Single(d => d.ItemId == "i2").ApprovedWeightedCredit);
        Assert.Equal(4.5d, review.Decisions.Single(d => d.ItemId == "i3").ApprovedWeightedCredit);
        var grade = await _db.Grades.SingleAsync();
        Assert.Equal(25, grade.GeneratedGrade);
        Assert.Equal(44, grade.EditedGrade);
        Assert.True(grade.IsFinalized);
        Assert.Equal(grade.Id, review.GradeId);
        var compatibility = await _db.AnalysisResults.SingleAsync();
        Assert.Equal(grade.Id, compatibility.GradeId);
        Assert.True(compatibility.IsApproved);
        Assert.Empty(compatibility.Criterias);
        _db.ChangeTracker.Clear();
        var stored = await _db.AtomicEvaluationJobs.AsNoTracking().SingleAsync();
        Assert.Equal(AtomicEvaluationStatus.Finalized, stored.Status);
        Assert.Equal(payload, stored.ResponsePayload);
        var persistedReview = (await Reviews.GetAsync(_teacherId, job.Id, default))!;
        Assert.Equal(review.Id, persistedReview.Id);
        Assert.Equal(4.5d, persistedReview.Decisions.Single(d => d.ItemId == "i3").ApprovedWeightedCredit);
        var projection = await Results.GetAsync(_teacherId, job.Id, default);
        Assert.Equal("Finalized", projection!.Job.Status);
        Assert.Equal(3d, projection.Verified!.CandidateScore);
        Assert.Equal(AtomicReviewOutcome.Conflict, (await Reviews.FinalizeAsync(_teacherId, job.Id, command, default)).Outcome);
        Assert.Equal("Finalized", (await Service.CancelAsync(_teacherId, job.Id, default))!.Status);
        Assert.Single(await _db.Grades.ToListAsync());
        Assert.Single(await _db.AtomicGradeReviews.ToListAsync());
        var guard = new LegacyGradingGuard(_db);
        Assert.True(await guard.IsAtomicGradeAsync(grade.Id, default));
        Assert.Null(await guard.RunAnalysisAsync<string>(job.DocumentId,
            () => throw new InvalidOperationException("Legacy analysis must not run"), default));
        _documents.VerifyNoOtherCalls();
        _semantic.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task FinalizationRequiresExplicitCompleteDecisionsAndReasonForUncertainty()
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        var response = Response(snapshot.ContextSha256);
        response.Verified.CandidateScore = 0;
        response.Verified.UnresolvedCredit = 100;
        response.Verified.ConditionalUpperScore = 100;
        response.Verified.Criteria[0].ConfirmedPoints = 0;
        response.Verified.Criteria[0].UnresolvedPoints = 10;
        response.Verified.Criteria[0].Items[0].EffectiveState = "InsufficientEvidence";
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null, response.ToByteArray());
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        foreach (var invalid in new FinalizeAtomicEvaluationCommand[]
        {
            new([]), new([new("unknown", true)]), new([new("i1", null)]),
            new([new("i1", true), new("i1", false)]), new([new("i1", false)])
        })
        {
            Assert.Equal(AtomicReviewOutcome.Invalid, (await Reviews.FinalizeAsync(_teacherId, job.Id, invalid, default)).Outcome);
        }
        Assert.Empty(await _db.Grades.ToListAsync());
        Assert.Empty(await _db.AtomicGradeReviews.ToListAsync());
        var published = await Reviews.FinalizeAsync(_teacherId, job.Id,
            new([new("i1", false, "Reviewed original PDF; no supporting evidence.")]), default);
        Assert.Equal(AtomicReviewOutcome.Published, published.Outcome);
        Assert.Equal(0d, published.Review!.ApprovedScore);
        Assert.Equal(0, (await _db.Grades.SingleAsync()).EditedGrade);
    }

    [Theory]
    [InlineData(AtomicEvaluationStatus.NoScore)]
    [InlineData(AtomicEvaluationStatus.Failed)]
    [InlineData(AtomicEvaluationStatus.Interrupted)]
    public async Task NonReviewableJobCannotPublishGrade(AtomicEvaluationStatus status)
    {
        var job = await ClaimAsync();
        job.Finish(status, "test_failure");
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        Assert.Equal(AtomicReviewOutcome.Conflict, (await Reviews.FinalizeAsync(_teacherId, job.Id,
            new([new("i1", true)]), default)).Outcome);
        Assert.Empty(await _db.Grades.ToListAsync());
    }

    [Fact]
    public async Task FinalizationDoesNotOverwriteAnExistingLegacyGrade()
    {
        var job = await ClaimAsync();
        var snapshot = Snapshot();
        job.RecordExtraction(snapshot.SnapshotId, snapshot.ToByteArray());
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null, Response(snapshot.ContextSha256).ToByteArray());
        _db.Grades.Add(new Grade { Id = Guid.NewGuid(), AssignmentId = job.AssignmentId,
            DocumentId = job.DocumentId, GeneratedGrade = 77, IsFinalized = true });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        Assert.Equal(AtomicReviewOutcome.Conflict, (await Reviews.FinalizeAsync(_teacherId, job.Id,
            new([new("i1", true)]), default)).Outcome);
        Assert.Equal(77, (await _db.Grades.SingleAsync()).GeneratedGrade);
        Assert.Empty(await _db.AtomicGradeReviews.ToListAsync());
    }

    private ServiceProvider BuildWorkerServices()
    {
        var services = new ServiceCollection();
        services.AddScoped<AppDbContext>(_ => new AppDbContext(_dbOptions));
        services.AddSingleton(_options);
        services.AddSingleton<IDocumentProcessingClient>(_documents.Object);
        services.AddSingleton<ISemanticAnalysisClient>(_semantic.Object);
        services.AddScoped<TeacherAssignmentAccess>();
        services.AddScoped<AtomicEvaluationProcessor>();
        return services.BuildServiceProvider();
    }

    private async Task WaitForStatusAsync(Guid jobId, AtomicEvaluationStatus expected, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            await using var db = new AppDbContext(_dbOptions);
            var status = await db.AtomicEvaluationJobs.AsNoTracking().Where(j => j.Id == jobId)
                .Select(j => j.Status).SingleAsync(token);
            if (status == expected)
            {
                return;
            }

            Assert.True(status is AtomicEvaluationStatus.Queued or AtomicEvaluationStatus.Running,
                $"Expected {expected}, but job stopped with status {status}.");
            await Task.Delay(50, token);
        }
    }

    private async Task<AtomicEvaluationJob> ClaimAsync()
    {
        var result = await Service.EnqueueAsync(_teacherId, _documentId, _version.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Accepted, result.Result);
        var job = await _db.AtomicEvaluationJobs.SingleAsync(j => j.Id == result.Job!.Id);
        job.Start();
        await _db.SaveChangesAsync();
        return job;
    }

    private ExtractionSnapshot Snapshot()
    {
        const string evidence = "[SGS evidence v2]\n[page 1]\nModel text.";
        return new ExtractionSnapshot { SnapshotId = new string('b', 64), StorageId = _storageId,
            SourceSha256 = new string('c', 64), ExtractionProfile = "test-local-ocr-v1", EvidenceFormat = "sgs-structured-v2",
            Mode = DocumentExtractionMode.Ocr, Format = DocumentProcessing.Contracts.Protos.DocumentFormat.Pdf, Status = DocumentExtractionStatus.Partial,
            PageCount = 1, CanonicalText = evidence,
            ContextSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(evidence))).ToLowerInvariant() };
    }

    private AtomicDocumentResponse Response(string contextHash)
    {
        AtomicPassResult Pass(string method) => new()
        {
            MethodVersion = method, MaxScore = 100, CandidateScore = 100, ConditionalUpperScore = 100,
            RiskIndicator = 0.4, RequiresTeacherReview = true,
            Criteria = { new AtomicCriterionResult { Id = "c1", MaxScore = 10, ConfirmedPoints = 10,
                Items = { new AtomicItemResult { Judgment = new AtomicItemJudgment { ItemId = "i1", State = "supported" },
                    EffectiveState = "supported", EffectiveCredit = 10 } } } }
        };
        return new AtomicDocumentResponse { ContextSha256 = contextHash, RubricSha256 = new string('d', 64),
            Initial = Pass("llm-atomic-v2"), Verified = Pass("adaptive-verified-compact-v1"),
            VerificationStatus = "skipped", ModelCalls = { new AtomicPromptCall { Prompt = "EvaluateAtomicRubric",
                Diagnostics = new ModelCallDiagnostics { Model = _options.Model, Provider = _options.Provider,
                    Requests = 1, HttpStatus = 200, FinishReason = "stop", TransportComparable = true } } } };
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();
}
