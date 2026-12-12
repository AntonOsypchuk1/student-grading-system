using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using SGS.API.DTOs;
using SGS.API.Validation.Auth;
using SGS.Application.DTOs;
using SGS.IntegrationTests.Controllers.Bases;

namespace SGS.IntegrationTests.Controllers;

public sealed class AuthRequestValidationTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Register_WithInvalidEmailAndNullName_ReturnsBothErrors()
    {
        var request = new RegisterUserCommand
        {
            Email = "invalid", FullName = null!, Login = "test-user", Password = "Password123!", Role = "Student"
        };

        var response = await _client.PostAsJsonAsync("/api/auth/register", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("The Email field is not a valid e-mail address.",
            Assert.Single(problem.Errors[nameof(RegisterUserCommand.Email)]));
        Assert.Contains(nameof(RegisterUserCommand.FullName), problem.Errors.Keys);
    }

    [Theory]
    [InlineData("logout")]
    [InlineData("refresh")]
    public async Task TokenRequest_WithEmptyToken_ReturnsExistingProblemDetails(string action)
    {
        await AuthenticateAsTeacher(_client);
        var response = await _client.PostAsJsonAsync($"/api/auth/{action}", new RefreshTokenRequestDto());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("Refresh token is required.", problem.Detail);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", true)]
    [InlineData("token", true)]
    public void TokenValidator_PreservesPreviousPresenceCheck(string? token, bool expected)
    {
        var validator = new RefreshTokenRequestDtoValidator();
        Assert.Equal(expected, validator.Validate(new RefreshTokenRequestDto { RefreshToken = token! }).IsValid);
    }
}
