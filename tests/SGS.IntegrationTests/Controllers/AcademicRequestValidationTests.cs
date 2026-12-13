using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class AcademicRequestValidationTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task CreateGroup_WithInvalidNameAndDescription_ReturnsValidationProblem(string? name)
    {
        await AuthenticateAsTeacher(_client);
        var request = new CreateStudentsGroupDto { Name = name!, Description = new string('x', 501) };

        var response = await _client.PostAsJsonAsync("/api/groups", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("The Name field is required.", Assert.Single(problem.Errors[nameof(CreateStudentsGroupDto.Name)]));
        Assert.Single(problem.Errors[nameof(CreateStudentsGroupDto.Description)]);
    }

    [Fact]
    public async Task UpdateAssignment_WithInvalidFields_ReturnsAllValidationErrors()
    {
        await AuthenticateAsTeacher(_client);
        var request = new UpdateAssignmentCommand
        {
            Title = "A", Description = "Short", MaxAttempts = 11, GradingCriteria = []
        };

        var response = await _client.PutAsJsonAsync($"/api/assignments/update/{TestDataSeeder.GuidAssignment}", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal(3, problem.Errors.Count);
        Assert.Single(problem.Errors[nameof(UpdateAssignmentCommand.Title)]);
        Assert.Single(problem.Errors[nameof(UpdateAssignmentCommand.Description)]);
        Assert.Equal("The field MaxAttempts must be between 1 and 10.",
            Assert.Single(problem.Errors[nameof(UpdateAssignmentCommand.MaxAttempts)]));
    }
}
