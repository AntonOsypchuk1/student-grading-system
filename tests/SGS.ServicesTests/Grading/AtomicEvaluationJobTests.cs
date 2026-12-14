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
        var assignment = new Assignment { Id = _assignmentId, CourseId = course.Id, GroupId = group.Id,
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
            Mode = DocumentExtractionMode.Ocr, Format = DocumentFormat.Pdf, Status = DocumentExtractionStatus.Partial,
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
