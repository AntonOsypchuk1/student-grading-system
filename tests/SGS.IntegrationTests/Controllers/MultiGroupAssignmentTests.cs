using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;
using SGS.Domain.Enums;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class MultiGroupAssignmentTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private const string BaseUrl = "/api/assignments";

    [Fact]
    public async Task SharedAssignment_IsOneRecord_AndGradebooksRemainGroupScoped()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);
        var data = await SeedCourseAsync();
        var command = CreateCommand(data.CourseId, [data.FirstGroupId, data.SecondGroupId]);

        using var created = await client.PostAsJsonAsync($"{BaseUrl}/create", command);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assignment = await created.Content.ReadFromJsonAsync<AssignmentDto>();
        Assert.NotNull(assignment);
        Assert.Null(assignment.GroupId);
        Assert.Equal(command.GroupIds!.OrderBy(id => id), assignment.GroupIds.OrderBy(id => id));

        foreach (Guid groupId in command.GroupIds!)
        {
            var list = await client.GetFromJsonAsync<AssignmentDto[]>(
                $"{BaseUrl}/course?courseId={data.CourseId}&groupId={groupId}");
            Assert.Equal(assignment.Id, Assert.Single(list!).Id);
        }
        var byCourse = await client.GetFromJsonAsync<AssignmentDto[]>($"{BaseUrl}/course?courseId={data.CourseId}");
        Assert.Equal(assignment.Id, Assert.Single(byCourse!).Id);

        var excluded = await client.GetFromJsonAsync<AssignmentDto[]>($"{BaseUrl}/group/{data.ThirdGroupId}");
        Assert.Empty(excluded!);
        var byAssignment = await client.GetFromJsonAsync<GradingResultDto[]>(
            $"/api/grading/assignments/{assignment.Id}");
        Assert.Equal(new[] { data.FirstStudentId, data.SecondStudentId }.OrderBy(id => id),
            byAssignment!.Select(r => r.StudentId).OrderBy(id => id));
        var gradebook = await client.GetFromJsonAsync<CourseGradingDto>(
            $"/api/grading/course/{data.CourseId}?groupId={data.SecondGroupId}");
        Assert.Equal(data.SecondStudentId, Assert.Single(Assert.Single(gradebook!.AssignmentResults).Results).StudentId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(
            $"/api/grading/course/{data.CourseId}&groupId={data.SecondGroupId}")).StatusCode);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.Assignments.CountAsync(a => a.CourseId == data.CourseId));
        Assert.Equal(2, await db.AssignmentGroups.CountAsync(g => g.AssignmentId == assignment.Id));

        var document = await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, data.FirstUserId);
        db.Grades.Add(new Grade
        {
            Id = Guid.NewGuid(), DocumentId = document.Id, AssignmentId = assignment.Id,
            GeneratedGrade = 80, EditedGrade = 0, IsFinalized = true
        });
        await db.SaveChangesAsync();

        await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, data.FirstUserId, "ungraded.pdf");

        var groups = await client.GetFromJsonAsync<GroupDto[]>($"/api/groups/course/{data.CourseId}");
        var member = Assert.Single(groups!.Single(group => group.Id == data.FirstGroupId).Students);
        Assert.Equal(data.FirstStudentId, member.Id);
        Assert.Equal(data.FirstUserId, member.UserId);
        Assert.NotEqual(member.Id, member.UserId);

        var allGroups = await client.GetFromJsonAsync<CourseGradingDto>($"/api/grading/course/{data.CourseId}");
        Assert.Equal(2, allGroups!.Students.Count);
        var results = Assert.Single(allGroups.AssignmentResults).Results;
        Assert.Equal(2, results.Count);
        var published = results.Single(result => result.StudentId == data.FirstStudentId);
        Assert.Equal(document.Id, published.DocumentId);
        Assert.Equal(0, published.EditedGrade);
        Assert.Null(results.Single(result => result.StudentId == data.SecondStudentId).SubmissionDate);

        using var firstGroupOnly = await client.PostAsJsonAsync($"{BaseUrl}/create",
            CreateCommand(data.CourseId, [data.FirstGroupId]));
        Assert.Equal(HttpStatusCode.Created, firstGroupOnly.StatusCode);
        var firstAssignment = await firstGroupOnly.Content.ReadFromJsonAsync<AssignmentDto>();
        var updated = await client.GetFromJsonAsync<CourseGradingDto>($"/api/grading/course/{data.CourseId}");
        Assert.Equal(2, updated!.AssignmentResults.Count);
        var firstGroupResults = updated.AssignmentResults.Single(item => item.Id == firstAssignment!.Id).Results;
        Assert.Equal(data.FirstStudentId, Assert.Single(firstGroupResults).StudentId);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("foreign")]
    [InlineData("missing")]
    [InlineData("both")]
    [InlineData("empty-guid")]
    public async Task Create_InvalidGroupSelection_ReturnsBadRequest(string scenario)
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);
        var data = await SeedCourseAsync();
        var command = CreateCommand(data.CourseId, scenario switch
        {
            "empty" => [],
            "duplicate" => [data.FirstGroupId, data.FirstGroupId],
            "foreign" => [data.FirstGroupId, data.ForeignGroupId],
            "missing" => [Guid.NewGuid()],
            "empty-guid" => [Guid.Empty],
            _ => [data.FirstGroupId]
        });
        if (scenario == "both")
            command.GroupId = data.SecondGroupId;

        using var response = await client.PostAsJsonAsync($"{BaseUrl}/create", command);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.Assignments.AnyAsync(a => a.CourseId == data.CourseId));
    }

    [Fact]
    public async Task Update_ReplacesGroupSelection_AndOmissionPreservesIt()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);
        var data = await SeedCourseAsync();
        using var created = await client.PostAsJsonAsync($"{BaseUrl}/create",
            CreateCommand(data.CourseId, [data.FirstGroupId, data.SecondGroupId]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assignment = await created.Content.ReadFromJsonAsync<AssignmentDto>();
        Assert.NotNull(assignment);
        var update = new UpdateAssignmentCommand
        {
            Title = assignment.Title, Description = assignment.Description,
            DueDate = assignment.DueDate, MaxAttempts = assignment.MaxAttempts,
            GroupIds = [data.SecondGroupId, data.ThirdGroupId]
        };
        using var changed = await client.PutAsJsonAsync($"{BaseUrl}/update/{assignment.Id}", update);
        Assert.Equal(HttpStatusCode.Created, changed.StatusCode);
        update.GroupIds = null;
        update.Title = "Shared assignment updated";
        using var preserved = await client.PutAsJsonAsync($"{BaseUrl}/update/{assignment.Id}", update);
        Assert.Equal(HttpStatusCode.Created, preserved.StatusCode);
        var current = await client.GetFromJsonAsync<AssignmentDto>($"{BaseUrl}/{assignment.Id}");
        Assert.Equal(update.Title, current!.Title);
        Assert.Equal(new[] { data.SecondGroupId, data.ThirdGroupId }.OrderBy(id => id), current.GroupIds.OrderBy(id => id));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(2, await db.AssignmentGroups.CountAsync(g => g.AssignmentId == assignment.Id));
    }

    [Fact]
    public async Task ExistingSubmission_PreventsGroupRemoval()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);
        var data = await SeedCourseAsync();
        using var created = await client.PostAsJsonAsync($"{BaseUrl}/create",
            CreateCommand(data.CourseId, [data.FirstGroupId, data.SecondGroupId]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assignment = await created.Content.ReadFromJsonAsync<AssignmentDto>();
        Assert.NotNull(assignment);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await TestDataSeeder.CreateTestDocumentAsync(db, assignment.Id, data.FirstUserId);
        }
        var update = new UpdateAssignmentCommand
        {
            Title = assignment.Title, Description = assignment.Description, DueDate = assignment.DueDate,
            MaxAttempts = assignment.MaxAttempts, GroupIds = [data.SecondGroupId]
        };
        using var response = await client.PutAsJsonAsync($"{BaseUrl}/update/{assignment.Id}", update);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var current = await client.GetFromJsonAsync<AssignmentDto>($"{BaseUrl}/{assignment.Id}");
        Assert.Equal(2, current!.GroupIds.Count);
    }

    [Fact]
    public async Task Upload_StudentOutsideSelectedGroups_IsRejected()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);
        var data = await SeedCourseAsync();
        using var created = await client.PostAsJsonAsync($"{BaseUrl}/create",
            CreateCommand(data.CourseId, [data.FirstGroupId, data.SecondGroupId]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var assignment = await created.Content.ReadFromJsonAsync<AssignmentDto>();
        Assert.NotNull(assignment);
        await AuthenticateAsStudent(client);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(TestDataSeeder.GuidStudent.ToString()), "UserId");
        form.Add(new StringContent(assignment.Id.ToString()), "AssignmentId");
        form.Add(new ByteArrayContent("test document"u8.ToArray()), "File", "submission.pdf");
        using var response = await client.PostAsync("/api/documents/upload", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static CreateAssignmentCommand CreateCommand(Guid courseId, IReadOnlyList<Guid> groupIds) => new()
    {
        CourseId = courseId, GroupIds = groupIds, Title = "Shared assignment",
        Description = "Explain the assignment topic.", MaxAttempts = 3, DueDate = DateTime.UtcNow.AddDays(7)
    };

    private async Task<Fixture> SeedCourseAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var teacher = await db.Teachers.FirstAsync(t => t.UserId == TestDataSeeder.GuidTeacher);
        StudentsGroup NewGroup() => new() { Id = Guid.NewGuid(), Name = $"Group {Guid.NewGuid():N}", CreatedAt = DateTime.UtcNow };
        var first = NewGroup();
        var second = NewGroup();
        var third = NewGroup();
        var foreign = NewGroup();
        Student NewStudent(StudentsGroup group)
        {
            var userId = Guid.NewGuid();
            return new Student
            {
                Id = Guid.NewGuid(), Group = group, GroupId = group.Id, UserId = userId,
                User = new User { Id = userId, FullName = "Synthetic student", Login = $"s{userId:N}",
                    Email = $"{userId:N}@example.invalid", PasswordHash = "unused", Role = UserRole.Student }
            };
        }
        var firstStudent = NewStudent(first);
        var secondStudent = NewStudent(second);
        var course = new Course
        {
            Id = Guid.NewGuid(), Title = "Shared assignment course", Description = "Multi-group regression",
            Teachers = [teacher], StudentsGroups = [first, second, third]
        };
        db.StudentGroups.AddRange(first, second, third, foreign);
        db.Students.AddRange(firstStudent, secondStudent);
        db.Courses.Add(course);
        await db.SaveChangesAsync();
        return new(course.Id, first.Id, second.Id, third.Id, foreign.Id,
            firstStudent.Id, secondStudent.Id, firstStudent.UserId);
    }

    private sealed record Fixture(Guid CourseId, Guid FirstGroupId, Guid SecondGroupId, Guid ThirdGroupId,
        Guid ForeignGroupId, Guid FirstStudentId, Guid SecondStudentId, Guid FirstUserId);
}
