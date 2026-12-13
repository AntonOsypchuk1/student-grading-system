using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class GradingRequestValidationTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateCriteria_WithInvalidFields_ReturnsValidationProblem()
    {
        await AuthenticateAsTeacher(_client);
        var response = await _client.PostAsJsonAsync("/api/criteria/create", new CreateGradingCriteriaCommand());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Single(problem.Errors[nameof(CreateGradingCriteriaCommand.AssignmentId)]);
        Assert.Single(problem.Errors[nameof(CreateGradingCriteriaCommand.Description)]);
    }

    [Fact]
    public async Task CreateBatchCriteria_WithEmptyList_ReturnsValidationProblem()
    {
        await AuthenticateAsTeacher(_client);
        var response = await _client.PostAsJsonAsync("/api/criteria/create-multiple", new CreateGradingCriteriaBatchCommand());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Single(problem.Errors[nameof(CreateGradingCriteriaBatchCommand.Criteria)]);
    }

    [Fact]
    public async Task CreateBatchCriteria_WithInvalidItems_ReturnsIndexedValidationErrors()
    {
        await AuthenticateAsTeacher(_client);
        var command = new CreateGradingCriteriaBatchCommand
        {
            Criteria = [new() { Description = "First" }, new() { AssignmentId = TestDataSeeder.GuidAssignment }]
        };

        var response = await _client.PostAsJsonAsync("/api/criteria/create-multiple", command);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Single(problem.Errors["Criteria[0].AssignmentId"]);
        Assert.Single(problem.Errors["Criteria[1].Description"]);
    }
}
