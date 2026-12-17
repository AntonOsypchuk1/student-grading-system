using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SemanticAnalysis.Service.Protos;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;
using SGS.DbContext.Data;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.Domain.Entities;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class AtomicEvaluationResultControllerTests(CustomWebApplicationFactory<Program> factory)
    : BaseControllerTests
{
    [Fact]
    public async Task ResultAndDocumentLookupRequireCurrentCourseTeacherAndNeverStartGrading()
    {
        using var client = factory.CreateClient();
        var (owned, unrelated) = await SeedJobsAsync();
        string resultUrl = $"/api/atomic-evaluations/{owned.Id}/result";
        string documentUrl = $"/api/atomic-evaluations/documents/{owned.DocumentId}";

        using (var anonymous = await client.GetAsync(resultUrl))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        await AuthenticateAsStudent(client);
        using (var forbidden = await client.GetAsync(resultUrl))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        using (var forbidden = await client.GetAsync(documentUrl))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        await AuthenticateAsTeacher(client);
        using var deniedResult = await client.GetAsync($"/api/atomic-evaluations/{unrelated.Id}/result");
        using var deniedDocument = await client.GetAsync($"/api/atomic-evaluations/documents/{unrelated.DocumentId}");
        using var missing = await client.GetAsync($"/api/atomic-evaluations/{Guid.NewGuid()}/result");
        Assert.Equal(HttpStatusCode.NotFound, deniedResult.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deniedDocument.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var found = await client.GetFromJsonAsync<AtomicEvaluationJobDto>(documentUrl);
        Assert.Equal(owned.Id, found!.Id);
        using var response = await client.GetAsync(resultUrl);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore == true);
        var pending = await response.Content.ReadFromJsonAsync<AtomicEvaluationResultDto>();
        Assert.Equal("pending", pending!.Availability);
        Assert.Equal("Queued", pending.Job.Status);
        Assert.Null(pending.Verified);
        Assert.Empty(pending.Evidence);
        Assert.Empty(pending.ModelCalls);
    }

    [Fact]
    public async Task PublicationRequiresCourseTeacherAndReviewableJobAndLegacyAnalysisIsRetired()
    {
        using var client = factory.CreateClient();
        var (owned, unrelated) = await SeedJobsAsync();
        var command = new FinalizeAtomicEvaluationCommand([new("i1", true)]);
        string finalize = $"/api/atomic-evaluations/{owned.Id}/finalize";
        string review = $"/api/atomic-evaluations/{owned.Id}/review";
        using (var anonymous = await client.PostAsJsonAsync(finalize, command))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        await AuthenticateAsStudent(client);
        using (var forbidden = await client.PostAsJsonAsync(finalize, command))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        await AuthenticateAsTeacher(client);
        using var denied = await client.PostAsJsonAsync($"/api/atomic-evaluations/{unrelated.Id}/finalize", command);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var pending = await client.PostAsJsonAsync(finalize, command);
        Assert.Equal(HttpStatusCode.Conflict, pending.StatusCode);
        using var unpublished = await client.GetAsync(review);
        Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);
        using var legacy = await client.PostAsync($"/api/grading/analyze/{owned.DocumentId}", null);
        Assert.Equal(HttpStatusCode.NotFound, legacy.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Grades.AnyAsync(g => g.DocumentId == owned.DocumentId));
    }

    private async Task<(AtomicEvaluationJob Owned, AtomicEvaluationJob Unrelated)> SeedJobsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var teacher = await db.Teachers.FirstAsync(t => t.UserId == TestDataSeeder.GuidTeacher);
        var ownedCourse = new Course { Id = Guid.NewGuid(), Title = "Evaluation result course",
            Description = "Owned course", Teachers = [teacher] };
        var unrelatedCourse = new Course { Id = Guid.NewGuid(), Title = "Unrelated result course",
            Description = "No course membership" };
        db.Courses.AddRange(ownedCourse, unrelatedCourse);
        var owned = SeedJob(ownedCourse.Id);
        var unrelated = SeedJob(unrelatedCourse.Id);
        await db.SaveChangesAsync();
        return (owned, unrelated);

        AtomicEvaluationJob SeedJob(Guid courseId)
        {
            var assignment = new Assignment { Id = Guid.NewGuid(), CourseId = courseId,
                AssignmentGroups = [new AssignmentGroup { GroupId = TestDataSeeder.GuidGroup }],
                Title = "Result test", Description = "Result test",
                DueDate = DateTime.UtcNow.AddDays(1), MaxAttempts = 1 };
            var document = new Document { Id = Guid.NewGuid(), AssignmentId = assignment.Id,
                UserId = TestDataSeeder.GuidStudent, FileName = "submission.pdf",
                FilePath = "dp-v1:" + new string('a', 64), UploadedAt = DateTime.UtcNow, AttemptNumber = 1 };
            var version = AtomicRubricDefinitionCodec.CreateVersion(assignment.Id, TestDataSeeder.GuidTeacher,
                new AtomicRubricDefinition("Explain the model", 100,
                    [new AtomicCriterionDefinition("c1", "Model", 10, 1,
                        [new AtomicItemDefinition("i1", 10, "Show the model", "Cite evidence")])]));
            var job = new AtomicEvaluationJob(document.Id, assignment.Id, version.Id, TestDataSeeder.GuidTeacher,
                new string('a', 64), "test-model", "test-provider", 8192, 3);
            db.Assignments.Add(assignment);
            db.Documents.Add(document);
            db.AtomicRubricVersions.Add(version);
            db.AtomicEvaluationJobs.Add(job);
            return job;
        }
    }
}
