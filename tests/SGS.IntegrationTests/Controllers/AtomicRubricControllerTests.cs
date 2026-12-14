using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SGS.Application.DTOs;
using SGS.DbContext.Data;
using SGS.Domain.Entities;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class AtomicRubricControllerTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    [Fact]
    public async Task Publish_RepeatOperation_ReturnsSameVersion()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsTeacher(client);
        var (owned, _, _) = await CreateAssignmentsAsync();
        var url = $"/api/assignments/{owned}/atomic-rubrics";
        Guid id = Guid.NewGuid();
        client.DefaultRequestHeaders.Add("Idempotency-Key", id.ToString());
        var definition = new AtomicRubricDefinition("Explain the model.", 10,
            [new AtomicCriterionDefinition("c1", "Model", 10, 10,
                [new AtomicItemDefinition("i1", 10, "Show the model", "Cite the diagram")])]);

        using var first = await client.PostAsJsonAsync(url, definition);
        using var retry = await client.PostAsJsonAsync(url, definition);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        var version = await retry.Content.ReadFromJsonAsync<AtomicRubricVersionDto>();
        Assert.Equal(id, version!.Id);
        Assert.Equal(id, Assert.Single((await client.GetFromJsonAsync<AtomicRubricVersionSummaryDto[]>(url))!).Id);

        using var changed = await client.PostAsJsonAsync(url, definition with { Question = "Different definition." });
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [Fact]
    public async Task OnlyCourseTeacherCanPublishAndRetrieveImmutableRubricVersions()
    {
        using var client = factory.CreateClient();
        var (owned, otherOwned, unowned) = await CreateAssignmentsAsync();
        string url = $"/api/assignments/{owned}/atomic-rubrics";
        string unownedUrl = $"/api/assignments/{unowned}/atomic-rubrics";
        var definition = new AtomicRubricDefinition("Explain the model.", 100,
            [new AtomicCriterionDefinition("c1", "Model", 10, 1,
                [new AtomicItemDefinition("i1", 10, "Show the model", "Cite the submitted diagram")])]);

        using (var anonymous = await client.GetAsync(url))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        await AuthenticateAsStudent(client);
        using (var forbidden = await client.PostAsJsonAsync(url, definition))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        using (var forbidden = await client.GetAsync(url))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        await AuthenticateAsTeacher(client);
        using (var unownedResponse = await client.PostAsJsonAsync(unownedUrl, definition))
        {
            Assert.Equal(HttpStatusCode.NotFound, unownedResponse.StatusCode);
        }
        using (var unownedResponse = await client.GetAsync(unownedUrl))
        {
            Assert.Equal(HttpStatusCode.NotFound, unownedResponse.StatusCode);
        }

        var initial = await client.GetFromJsonAsync<AtomicRubricVersionSummaryDto[]>(url);
        Assert.Empty(initial!);
        using (var invalid = await client.PostAsJsonAsync(url, definition with { Criteria = [] }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        var first = await PublishAsync(definition);
        var second = await PublishAsync(definition with { Question = "Explain the revised model." });
        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.DefinitionSha256, second.DefinitionSha256);
        Assert.Equal(owned, first.AssignmentId);
        Assert.Equal(TestDataSeeder.GuidTeacher, first.PublishedByUserId);

        var list = await client.GetFromJsonAsync<AtomicRubricVersionSummaryDto[]>(url);
        Assert.Equal(2, list!.Length);
        Assert.Contains(list, v => v.Id == first.Id);
        Assert.Contains(list, v => v.Id == second.Id);
        var saved = await client.GetFromJsonAsync<AtomicRubricVersionDto>($"{url}/{first.Id}");
        Assert.NotNull(saved);
        Assert.Equal(first.DefinitionSha256, saved.DefinitionSha256);
        Assert.Equal(definition.Question, saved.Definition.Question);
        Assert.Equal("i1", Assert.Single(Assert.Single(saved.Definition.Criteria).Items).Id);

        using var wrongAssignment = await client.GetAsync($"/api/assignments/{otherOwned}/atomic-rubrics/{first.Id}");
        Assert.Equal(HttpStatusCode.NotFound, wrongAssignment.StatusCode);
        using var missing = await client.GetAsync($"{url}/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        async Task<AtomicRubricVersionDto> PublishAsync(AtomicRubricDefinition body)
        {
            using var response = await client.PostAsJsonAsync(url, body);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var version = await response.Content.ReadFromJsonAsync<AtomicRubricVersionDto>();
            Assert.NotNull(version);
            return version;
        }
    }

    private async Task<(Guid Owned, Guid OtherOwned, Guid Unowned)> CreateAssignmentsAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var teacher = await db.Teachers.FirstAsync(t => t.UserId == TestDataSeeder.GuidTeacher);
        var ownedCourse = new Course
        {
            Id = Guid.NewGuid(), Title = "Rubric test course", Description = "Owned course", Teachers = [teacher]
        };
        var unownedCourse = new Course
        {
            Id = Guid.NewGuid(), Title = "Other rubric test course", Description = "No teacher membership"
        };
        db.Courses.AddRange(ownedCourse, unownedCourse);
        var owned = CreateAssignment(ownedCourse.Id);
        var otherOwned = CreateAssignment(ownedCourse.Id);
        var unowned = CreateAssignment(unownedCourse.Id);
        db.Assignments.AddRange(owned, otherOwned, unowned);
        await db.SaveChangesAsync();
        return (owned.Id, otherOwned.Id, unowned.Id);
    }

    private static Assignment CreateAssignment(Guid courseId) => new()
    {
        Id = Guid.NewGuid(),
        CourseId = courseId,
        AssignmentGroups = [new AssignmentGroup { GroupId = TestDataSeeder.GuidGroup }],
        Title = "Atomic rubric API test",
        Description = "Explicitly authored rubric",
        MaxAttempts = 1,
        DueDate = DateTime.UtcNow.AddDays(7)
    };
}
