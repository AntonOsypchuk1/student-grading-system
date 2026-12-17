using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.DTOs;
using SGS.Application.Services.Grading;
using SGS.DbContext.Data;
using SGS.Domain.Entities;
using SGS.Domain.Enums;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class StudentSubmissionControllerTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    [Fact]
    public async Task StudentCannotReadAnotherUsersSubmissionOrTeacherGrades()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var assignment = await TestDataSeeder.CreateTestAssignmentAsync(db);
        var own = await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, TestDataSeeder.GuidStudent);
        // A separate user is not needed to authenticate the negative request: the actor is the seeded student.
        var foreign = await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, TestDataSeeder.GuidTeacher);
        using var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/student/submissions")).StatusCode);
        await AuthenticateAsStudent(client);
        var listed = await client.GetFromJsonAsync<StudentSubmissionDto[]>($"/api/student/assignments/{assignment.Id}/submissions");
        Assert.Equal(own.Id, Assert.Single(listed!).Id);
        foreach (var path in new[] { $"/api/student/submissions/{foreign.Id}/result", $"/api/documents/{foreign.Id}",
                     $"/api/documents/{foreign.Id}/download", $"/api/documents/user/{TestDataSeeder.GuidTeacher}" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/documents/{foreign.Id}")).StatusCode);
        var legacy = await client.GetFromJsonAsync<DocumentDto[]>($"/api/documents/assignment/{assignment.Id}");
        Assert.Equal(own.Id, Assert.Single(legacy!).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/grading/assignments/{assignment.Id}")).StatusCode);
        using var upload = new MultipartFormDataContent();
        upload.Add(new StringContent(TestDataSeeder.GuidTeacher.ToString()), "UserId");
        upload.Add(new StringContent(assignment.Id.ToString()), "AssignmentId");
        upload.Add(new ByteArrayContent("PDF"u8.ToArray()), "File", "work.pdf");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/documents/upload", upload)).StatusCode);
        await AuthenticateAsTeacher(client);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/student/submissions")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/documents/{own.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/grading/by-document/{own.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/grading/{Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task PublishedPartialCreditUsesFrozenRubricAndShowsTeacherFeedback()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var assignment = await TestDataSeeder.CreateTestAssignmentAsync(db);
        var document = await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, TestDataSeeder.GuidStudent);
        var pending = await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, TestDataSeeder.GuidStudent);
        var version = AtomicRubricDefinitionCodec.CreateVersion(assignment.Id, TestDataSeeder.GuidTeacher,
            new AtomicRubricDefinition("Question", 100, [
                new AtomicCriterionDefinition("c1", "Frozen criterion", 10, 1, [
                    new AtomicItemDefinition("i1", 5, "First requirement", "Internal evidence rule"),
                    new AtomicItemDefinition("i2", 5, "Second requirement", "Internal evidence rule")]),
                new AtomicCriterionDefinition("c2", "Other criterion", 10, 3, [new AtomicItemDefinition("i3", 10, "Third requirement", "Evidence")]) ]));
        db.AtomicRubricVersions.Add(version);
        // Seed an already approved review without executing the worker or model provider.
        var job = new AtomicEvaluationJob(document.Id, assignment.Id, version.Id, TestDataSeeder.GuidTeacher,
            "storage", "private-model", "private-provider", 1000, 4);
        job.Start();
        job.Finish(AtomicEvaluationStatus.ReviewRequired, null);
        job.MarkFinalized();
        db.AtomicEvaluationJobs.Add(job);
        var grade = new Grade { Id = Guid.NewGuid(), DocumentId = document.Id, AssignmentId = assignment.Id, GeneratedGrade = 100, EditedGrade = 5, IsFinalized = true };
        db.Grades.Add(grade);
        var decisions = new AtomicReviewedItemDto[] {
            new("c1", "i1", "Supported", true, 5, 5, "Teacher requirement feedback"),
            new("c1", "i2", "Supported", false, 5, 0, "Teacher requirement feedback"),
            new("c2", "i3", "Supported", false, 10, 0, "Teacher requirement feedback") };
        db.AtomicGradeReviews.Add(new AtomicGradeReview(job.Id, grade.Id, TestDataSeeder.GuidTeacher, 100, 5, 100, 5,
            JsonSerializer.Serialize(decisions, new JsonSerializerOptions(JsonSerializerDefaults.Web)), "Teacher final feedback"));
        db.Grades.Add(new Grade { DocumentId = pending.Id, AssignmentId = assignment.Id, GeneratedGrade = 99, IsFinalized = false });
        var newerVersion = AtomicRubricDefinitionCodec.CreateVersion(assignment.Id, TestDataSeeder.GuidTeacher,
            new AtomicRubricDefinition("New question", 100, [new AtomicCriterionDefinition("new", "New criterion", 10, 1,
                [new AtomicItemDefinition("new-item", 10, "New requirement", "Evidence")])]));
        db.AtomicRubricVersions.Add(newerVersion);
        await db.SaveChangesAsync();
        using var client = factory.CreateClient();
        await AuthenticateAsStudent(client);
        var pendingResult = await client.GetFromJsonAsync<StudentSubmissionResultDto>($"/api/student/submissions/{pending.Id}/result");
        Assert.Equal("submitted", pendingResult!.Submission.Status);
        Assert.Null(pendingResult.Submission.PublishedGrade);
        Assert.Null(pendingResult.Assessment);
        var response = await client.GetAsync($"/api/student/submissions/{document.Id}/result");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-model", json);
        Assert.DoesNotContain("Internal evidence rule", json);
        Assert.DoesNotContain("candidateScore", json);
        Assert.DoesNotContain("filePath", json);
        var result = JsonSerializer.Deserialize<StudentSubmissionResultDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("published", result.Submission.Status);
        Assert.Equal(5, result.Submission.PublishedGrade);
        Assert.Equal(version.Id, result.Assessment!.RubricVersionId);
        Assert.Equal(5d, result.Assessment.ApprovedScore);
        Assert.NotNull(result.Submission.PublishedAtUtc);
        Assert.Equal("Teacher final feedback", result.Assessment.TeacherComment);
        var criterion = result.Assessment.Criteria[0];
        Assert.Equal("Frozen criterion", criterion.Title);
        Assert.Equal(25d, criterion.MaxPoints);
        Assert.Equal(5d, criterion.Requirements[0].ApprovedPoints);
        Assert.Equal("Teacher requirement feedback", criterion.Requirements[0].TeacherComment);
        Assert.Equal(12.5d, criterion.Requirements[0].MaxPoints);
        Assert.Equal(0d, criterion.Requirements[1].ApprovedPoints);
        // The old student metadata API cannot disclose the provisional grade either.
        var old = await client.GetFromJsonAsync<DocumentDto[]>($"/api/documents/user/{TestDataSeeder.GuidStudent}");
        Assert.Null(old!.Single(d => d.Id == pending.Id).Grade);
    }
}
