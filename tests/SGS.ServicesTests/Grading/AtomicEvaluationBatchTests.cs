using Microsoft.EntityFrameworkCore;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;
using SGS.DbContext.Data;
using SGS.Domain.Entities;
using SGS.Domain.Enums;

namespace SGS.ServicesTests.Grading;

public sealed class AtomicEvaluationBatchTests : IAsyncLifetime
{
    private readonly DbContextOptions<AppDbContext> _dbOptions = new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
    private readonly AppDbContext _db;
    private readonly Guid _teacher = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _assignment = Guid.NewGuid();
    private readonly Guid _otherAssignment = Guid.NewGuid();
    private readonly string _storageId = new('a', 64);
    private readonly AtomicEvaluationOptions _options = new()
    {
        Enabled = true, Model = "test-model", Provider = "test-provider", MaxTokens = 8192, ReviewBudget = 3
    };
    private AtomicRubricVersion _version = null!;

    public AtomicEvaluationBatchTests()
    {
        _db = new AppDbContext(_dbOptions);
    }

    private AtomicEvaluationJobService Service(AppDbContext db) => new(db, new TeacherAssignmentAccess(db), _options);

    public async Task InitializeAsync()
    {
        var teacherUser = new User { Id = _teacher, Login = "teacher", FullName = "Teacher",
            Email = "teacher@example.invalid", Role = UserRole.Teacher, PasswordHash = "unused" };
        var studentUser = new User { Id = _student, Login = "student", FullName = "Student",
            Email = "student@example.invalid", Role = UserRole.Student, PasswordHash = "unused" };
        var teacher = new Teacher { Id = Guid.NewGuid(), User = teacherUser, UserId = _teacher };
        var group = new StudentsGroup { Id = Guid.NewGuid(), Name = "Group", CreatedAt = DateTime.UtcNow };
        var course = new Course { Id = Guid.NewGuid(), Title = "Course", Description = "Test", Teachers = [teacher] };
        _db.Users.AddRange(teacherUser, studentUser);
        _db.Teachers.Add(teacher);
        _db.StudentGroups.Add(group);
        _db.Courses.Add(course);
        foreach (Guid id in new[] { _assignment, _otherAssignment })
        {
            _db.Assignments.Add(new Assignment { Id = id, CourseId = course.Id,
                AssignmentGroups = [new AssignmentGroup { GroupId = group.Id }],
                Title = "Assignment", Description = "Test", DueDate = DateTime.UtcNow.AddDays(1), MaxAttempts = 1 });
        }
        _version = AtomicRubricDefinitionCodec.CreateVersion(_assignment, _teacher,
            new AtomicRubricDefinition("Explain the model", 100,
                [new AtomicCriterionDefinition("c1", "Model", 10, 1,
                    [new AtomicItemDefinition("i1", 10, "Show the model", "Cite evidence")])]));
        _db.AtomicRubricVersions.Add(_version);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private Guid AddDocument(Guid? assignment = null, string name = "work.pdf", Guid? student = null,
        DateTime? uploadedAt = null)
    {
        var id = Guid.NewGuid();
        var userId = student ?? Guid.NewGuid();
        if (student is null)
        {
            _db.Users.Add(new User { Id = userId, Login = userId.ToString(), FullName = "Student",
                Email = $"{userId}@example.invalid", Role = UserRole.Student, PasswordHash = "unused" });
        }
        _db.Documents.Add(new Document { Id = id, AssignmentId = assignment ?? _assignment,
            UserId = userId, AttemptNumber = 1, FileName = name, FilePath = "dp-v1:" + _storageId,
            UploadedAt = uploadedAt ?? DateTime.UtcNow });
        return id;
    }

    private StartAtomicEvaluationBatchCommand Command(params Guid[] documentIds) =>
        new(Guid.NewGuid(), _assignment, _version.Id, documentIds);

    [Fact]
    public async Task MixedBatchRetainsOutcomesAndReplayDoesNotCreateNewJobs()
    {
        Guid reused = AddDocument(), fresh = AddDocument(), foreign = AddDocument(_otherAssignment),
            invalid = AddDocument(name: "work.docx"), missing = Guid.NewGuid();
        await _db.SaveChangesAsync();
        var single = await Service(_db).EnqueueAsync(_teacher, reused, _version.Id, default);
        var command = Command(reused, fresh, foreign, invalid, missing);
        var outcome = await Service(_db).EnqueueBatchAsync(_teacher, command, default);
        Assert.Equal(AtomicEvaluationBatchOutcome.Accepted, outcome.Outcome);
        var batch = Assert.IsType<AtomicEvaluationBatchDto>(outcome.Batch);
        Assert.Equal(1, batch.Accepted);
        Assert.Equal(1, batch.Existing);
        Assert.Equal(3, batch.Rejected);
        Assert.Equal(2, batch.Active);
        Assert.Equal(2, batch.MaximumNewModelRequests);
        Assert.Equal(new[] { "Existing", "Accepted", "NotFound", "Conflict", "NotFound" },
            batch.Entries.Select(e => e.Admission));
        Assert.Equal(single.Job!.Id, batch.Entries[0].Job!.Id);
        Assert.All(batch.Entries.Skip(2), e => Assert.Null(e.Job));
        await using var reloaded = new AppDbContext(_dbOptions);
        var replay = await Service(reloaded).EnqueueBatchAsync(_teacher, command, default);
        Assert.Equal(AtomicEvaluationBatchOutcome.Existing, replay.Outcome);
        Assert.Equal(batch.Entries[1].Job!.Id, replay.Batch!.Entries[1].Job!.Id);
        Assert.Equal(2, await reloaded.AtomicEvaluationJobs.CountAsync());
        Assert.Single(await reloaded.AtomicEvaluationBatches.ToListAsync());
        Assert.Single((await Service(reloaded).ListBatchesAsync(_teacher, _assignment, default))!);
        Assert.Equal(AtomicEvaluationBatchOutcome.Conflict,
            (await Service(reloaded).EnqueueBatchAsync(_teacher, command with { DocumentIds = [fresh] }, default)).Outcome);
        Assert.Null(await Service(reloaded).GetBatchAsync(_student, command.BatchId, default));
        Assert.Null(await Service(reloaded).CancelBatchAsync(_student, command.BatchId, default));
        Assert.Null(await Service(reloaded).ListBatchesAsync(_student, _assignment, default));
    }

    [Fact]
    public async Task OnlyLatestAttemptCanStartNewEvaluation()
    {
        var now = DateTime.UtcNow;
        Guid earlier = AddDocument(student: _student, uploadedAt: now.AddMinutes(-1));
        Guid latest = AddDocument(student: _student, uploadedAt: now);
        await _db.SaveChangesAsync();

        var service = Service(_db);
        var single = await service.EnqueueAsync(_teacher, earlier, _version.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Conflict, single.Result);

        var batch = await service.EnqueueBatchAsync(_teacher, Command(earlier, latest), default);
        Assert.Equal(new[] { "Conflict", "Accepted" }, batch.Batch!.Entries.Select(entry => entry.Admission));
        Assert.Equal(latest, (await _db.AtomicEvaluationJobs.SingleAsync()).DocumentId);
    }

    [Fact]
    public async Task RerunPreservesThePreviousJobAndUsesTheLatestPublishedRubric()
    {
        Guid documentId = AddDocument();
        await _db.SaveChangesAsync();
        var service = Service(_db);
        var original = (await service.EnqueueAsync(_teacher, documentId, _version.Id, default)).Job!;
        Assert.Equal(AtomicEvaluationAdmissionResult.Conflict,
            (await service.RerunAsync(_teacher, original.Id, default)).Result);
        Assert.Equal(AtomicEvaluationAdmissionResult.NotFound,
            (await service.RerunAsync(_student, original.Id, default)).Result);

        var previous = await _db.AtomicEvaluationJobs.SingleAsync(j => j.Id == original.Id);
        previous.Start();
        previous.Finish(AtomicEvaluationStatus.ReviewRequired, null);
        var latest = AtomicRubricDefinitionCodec.CreateVersion(_assignment, _teacher,
            AtomicRubricDefinitionCodec.Read(_version));
        _db.AtomicRubricVersions.Add(latest);
        await _db.SaveChangesAsync();

        var rerun = await service.RerunAsync(_teacher, original.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Accepted, rerun.Result);
        Assert.Equal(latest.Id, rerun.Job!.RubricVersionId);
        Assert.Equal("Queued", rerun.Job.Status);
        Assert.Equal(original.Id, (await _db.AtomicEvaluationJobs.SingleAsync(j => j.Id == rerun.Job.Id)).PreviousJobId);
        Assert.Equal(rerun.Job.Id, (await service.GetByDocumentAsync(_teacher, documentId, default))!.Id);
        Assert.Equal("ReviewRequired", (await service.GetAsync(_teacher, original.Id, default))!.Status);

        var replay = await service.RerunAsync(_teacher, original.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Existing, replay.Result);
        Assert.Equal(rerun.Job.Id, replay.Job!.Id);
        Assert.Equal(2, await _db.AtomicEvaluationJobs.CountAsync());

        var current = await _db.AtomicEvaluationJobs.SingleAsync(j => j.Id == rerun.Job.Id);
        current.Start();
        current.Finish(AtomicEvaluationStatus.ReviewRequired, null);
        current.MarkFinalized();
        await _db.SaveChangesAsync();
        Assert.Equal(AtomicEvaluationAdmissionResult.Conflict,
            (await service.RerunAsync(_teacher, current.Id, default)).Result);
    }

    [Fact]
    public async Task MalformedUnauthorizedDisabledAndWrongRubricRequestsDoNotAdmitJobs()
    {
        Guid doc = AddDocument();
        await _db.SaveChangesAsync();
        var command = Command(doc);
        var service = Service(_db);
        Assert.Equal(AtomicEvaluationBatchOutcome.Invalid,
            (await service.EnqueueBatchAsync(_teacher, command with { DocumentIds = [doc, doc] }, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.Invalid,
            (await service.EnqueueBatchAsync(_teacher, command with { DocumentIds = [] }, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.Invalid,
            (await service.EnqueueBatchAsync(_teacher, command with { DocumentIds = null }, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.Invalid,
            (await service.EnqueueBatchAsync(_teacher, command with { DocumentIds = [Guid.Empty] }, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.Invalid,
            (await service.EnqueueBatchAsync(_teacher, command with { BatchId = Guid.Empty }, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.Invalid,
            (await service.EnqueueBatchAsync(_teacher, command with
            {
                DocumentIds = Enumerable.Range(0, AtomicEvaluationJobService.MaximumBatchDocuments + 1)
                    .Select(_ => Guid.NewGuid()).ToArray()
            }, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.NotFound,
            (await service.EnqueueBatchAsync(_student, command, default)).Outcome);
        Assert.Equal(AtomicEvaluationBatchOutcome.NotFound,
            (await service.EnqueueBatchAsync(_teacher, command with { AssignmentId = _otherAssignment }, default)).Outcome);
        var disabled = new AtomicEvaluationJobService(_db, new TeacherAssignmentAccess(_db), new AtomicEvaluationOptions());
        Assert.Equal(AtomicEvaluationBatchOutcome.Disabled,
            (await disabled.EnqueueBatchAsync(_teacher, command, default)).Outcome);
        Assert.Empty(await _db.AtomicEvaluationJobs.ToListAsync());
        Assert.Empty(await _db.AtomicEvaluationBatches.ToListAsync());
    }

    [Fact]
    public async Task GlobalCapacityIncludesSingleJobsAndRejectedEntriesAreNotSilentlyRetried()
    {
        var pendingIds = Enumerable.Range(0, AtomicEvaluationOptions.MaximumPendingJobs - 1)
            .Select(_ => AddDocument()).ToArray();
        Guid first = AddDocument(), overflow = AddDocument();
        await _db.SaveChangesAsync();
        foreach (Guid id in pendingIds)
        {
            _db.AtomicEvaluationJobs.Add(new AtomicEvaluationJob(id, _assignment, _version.Id, _teacher,
                _storageId, _options.Model, _options.Provider, _options.MaxTokens, _options.ReviewBudget));
        }
        await _db.SaveChangesAsync();
        var service = Service(_db);
        var command = Command(first, overflow, pendingIds[0]);
        var result = (await service.EnqueueBatchAsync(_teacher, command, default)).Batch!;
        Assert.Equal(new[] { "Accepted", "Full", "Existing" }, result.Entries.Select(e => e.Admission));
        Assert.Equal(AtomicEvaluationOptions.MaximumPendingJobs, await _db.AtomicEvaluationJobs.CountAsync());
        var single = await service.EnqueueAsync(_teacher, overflow, _version.Id, default);
        Assert.Equal(AtomicEvaluationAdmissionResult.Full, single.Result);
        await service.CancelAsync(_teacher, result.Entries[0].Job!.Id, default);
        var replay = (await service.EnqueueBatchAsync(_teacher, command, default)).Batch!;
        Assert.Equal("Full", replay.Entries[1].Admission);
        Assert.Null(replay.Entries[1].Job);
        Assert.Equal("Cancelled", replay.Entries[0].Job!.Status);
        Assert.Equal(1, replay.Unsuccessful);
        Assert.Equal(1, (await service.EnqueueBatchAsync(_teacher, Command(overflow), default)).Batch!.Accepted);
    }

    [Fact]
    public async Task BatchCancellationOnlyCancelsItsNewActiveJobsAndNeverPublishedResults()
    {
        Guid reused = AddDocument(), queued = AddDocument(), running = AddDocument(), completed = AddDocument();
        await _db.SaveChangesAsync();
        var service = Service(_db);
        await service.EnqueueAsync(_teacher, reused, _version.Id, default);
        var command = Command(reused, queued, running, completed);
        var receipt = (await service.EnqueueBatchAsync(_teacher, command, default)).Batch!;
        var runningJob = await _db.AtomicEvaluationJobs.SingleAsync(j => j.DocumentId == running);
        runningJob.Start();
        var completedJob = await _db.AtomicEvaluationJobs.SingleAsync(j => j.DocumentId == completed);
        completedJob.Start();
        completedJob.Finish(AtomicEvaluationStatus.ReviewRequired, null);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        var cancelled = (await service.CancelBatchAsync(_teacher, receipt.Id, default))!;
        Assert.Equal(new[] { "Queued", "Cancelled", "CancellationRequested", "ReviewRequired" },
            cancelled.Entries.Select(e => e.Job!.Status));
        Assert.Equal(2, cancelled.Active);
        Assert.Equal(1, cancelled.ReviewRequired);
        Assert.Equal(1, cancelled.Unsuccessful);
        Assert.Empty(await _db.Grades.ToListAsync());
    }

    [Fact]
    public async Task ConcurrentIdenticalAdmissionReturnsOneDurableReceipt()
    {
        Guid first = AddDocument(), second = AddDocument();
        await _db.SaveChangesAsync();
        var command = Command(first, second);
        await using var other = new AppDbContext(_dbOptions);
        var results = await Task.WhenAll(Service(_db).EnqueueBatchAsync(_teacher, command, default),
            Service(other).EnqueueBatchAsync(_teacher, command, default));
        Assert.Single(results, r => r.Outcome == AtomicEvaluationBatchOutcome.Accepted);
        Assert.Single(results, r => r.Outcome == AtomicEvaluationBatchOutcome.Existing);
        Assert.Equal(results[0].Batch!.Entries.Select(e => e.Job!.Id), results[1].Batch!.Entries.Select(e => e.Job!.Id));
        Assert.Equal(2, await _db.AtomicEvaluationJobs.CountAsync());
        Assert.Single(await _db.AtomicEvaluationBatches.ToListAsync());
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();
}
