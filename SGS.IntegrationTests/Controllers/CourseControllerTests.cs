using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.Controllers.Helpers;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public class CourseControllerTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();
    
    private const string BaseUrl = "/api/courses";

    [Fact]
    public async Task GetCourseById_WithValidId_ReturnsCourse()
    {
        // Act
        var response = await _client.GetAsync($"{BaseUrl}/{TestDataSeeder.GuidCourse1}");
        
        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var course = await response.Content.ReadFromJsonAsync<CourseDto>();
        Assert.NotNull(course);
        Assert.Equal(TestDataSeeder.GuidCourse1, course!.Id);
        Assert.Equal(TestDataSeeder.Course1.Title, course.Title);
    }

    [Fact]
    public async Task GetCoursesByTeacher_AsTeacher_ReturnsCourses()
    {
        await AuthenticateAsTeacher(_client);
        TestAuthHandler.CurrentRole = "Teacher";
        
        var response = await _client.GetAsync($"{BaseUrl}/teacher/{TestDataSeeder.GuidTeacher}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var courses = await response.Content.ReadFromJsonAsync<IEnumerable<CourseDto>>();
        
        Assert.NotNull(courses);
        Assert.NotEmpty(courses);
    }

    [Fact]
    public async Task GetCoursesByStudent_AsStudent_ReturnsCourses()
    {
        // Arrange
        await AuthenticateAsStudent(_client);

        // Act
        var response = await _client.GetAsync($"{BaseUrl}/student/{TestDataSeeder.GuidStudent}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var courses = await response.Content.ReadFromJsonAsync<IEnumerable<CourseDto>>();
        Assert.NotNull(courses);
        Assert.NotEmpty(courses!);
    }

    [Fact]
    public async Task CreateCourse_AsTeacher_ReturnsCreated()
    {
        await AuthenticateAsTeacher(_client);
        TestAuthHandler.CurrentRole = "Teacher";
        
        var command = new CreateCourseCommand()
        {
            Title = "New Test Course",
            Description = "Test Description"
        };

        var response = await _client.PostAsJsonAsync($"{BaseUrl}/create", command);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var course = await response.Content.ReadFromJsonAsync<CourseDto>();
        Assert.NotNull(course);
        Assert.Equal(command.Title, course!.Title);
    }

    [Fact]
    public async Task CreateCourse_WithInvalidLengths_ReturnsValidationProblem()
    {
        await AuthenticateAsTeacher(_client);
        TestAuthHandler.CurrentRole = "Teacher";

        var command = new CreateCourseCommand { Title = "A", Description = "Short" };
        var response = await _client.PostAsJsonAsync($"{BaseUrl}/create", command);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Equal("The field Title must be a string with a minimum length of 3 and a maximum length of 100.",
            Assert.Single(problem.Errors[nameof(CreateCourseCommand.Title)]));
        Assert.Equal("The field Description must be a string with a minimum length of 10 and a maximum length of 500.",
            Assert.Single(problem.Errors[nameof(CreateCourseCommand.Description)]));
    }

    [Fact]
    public async Task CreateCourse_WithNullTitleAndShortDescription_ReturnsBothErrors()
    {
        await AuthenticateAsTeacher(_client);
        TestAuthHandler.CurrentRole = "Teacher";

        var command = new CreateCourseCommand { Title = null!, Description = "Short" };
        var response = await _client.PostAsJsonAsync($"{BaseUrl}/create", command);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains(nameof(CreateCourseCommand.Title), problem.Errors.Keys);
        Assert.Contains(nameof(CreateCourseCommand.Description), problem.Errors.Keys);
    }

    [Fact]
    public async Task CreateCourse_WithoutAuth_ReturnsUnauthorized()
    {
        var command = new CreateCourseCommand
        {
            Description = "Unauthorized Course Description",
            Title = "Unauthorized Course"
        };

        HttpResponseMessage response;
        using (TestContext.SimulateUnauthorizedScope())
        {
            response = await _client.PostAsJsonAsync($"{BaseUrl}/create", command);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}