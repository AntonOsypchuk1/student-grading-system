using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using SGS.Application.DTOs;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public class CourseControllerTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();
    
    private const string BaseUrl = "/api/courses";

    [Fact]
    public async Task GetCourseById_WithValidId_ReturnsCourse()
    {
        await AuthenticateAsTeacher(_client);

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
        Assert.Equal(TestDataSeeder.GuidTeacher, Assert.Single(course.Teachers).UserId);

        using var addGroup = await _client.PostAsync($"{BaseUrl}/{course.Id}/groups/{TestDataSeeder.GuidGroup}", null);
        Assert.Equal(HttpStatusCode.OK, addGroup.StatusCode);
        var groups = await _client.GetFromJsonAsync<GroupDto[]>($"/api/groups/course/{course.Id}");
        Assert.Equal(TestDataSeeder.GuidGroup, Assert.Single(groups!).Id);
    }

    [Fact]
    public async Task TeacherOutsideCourse_CannotChangeMembershipOrAssignments()
    {
        using var client = factory.CreateClient();
        var login = Guid.NewGuid().ToString("N");
        var email = $"{login}@example.invalid";
        using var registration = await client.PostAsJsonAsync("/api/auth/register", new RegisterUserCommand
        {
            Login = login, Email = email, FullName = "Other teacher", Password = UserPassword, Role = "Teacher"
        });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        using var signedIn = await client.PostAsJsonAsync("/api/auth/login", new { Email = email, Password = UserPassword });
        var session = await signedIn.Content.ReadFromJsonAsync<AuthResponseDto>();
        Assert.NotNull(session);
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.Token);

        var courseId = TestDataSeeder.GuidCourse1;
        using var addTeacher = await client.PostAsync($"{BaseUrl}/{courseId}/teachers/{session.User.Id}", null);
        Assert.Equal(HttpStatusCode.Forbidden, addTeacher.StatusCode);
        using var addGroup = await client.PostAsync($"{BaseUrl}/{courseId}/groups/{TestDataSeeder.GuidGroup}", null);
        Assert.Equal(HttpStatusCode.Forbidden, addGroup.StatusCode);

        var create = new CreateAssignmentCommand
        {
            CourseId = courseId, GroupId = TestDataSeeder.GuidGroup, Title = "Another assignment",
            Description = "A valid assignment description.", MaxAttempts = 2, DueDate = DateTime.UtcNow.AddDays(7)
        };
        using var createResponse = await client.PostAsJsonAsync("/api/assignments/create", create);
        Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);
        using var updateResponse = await client.PutAsJsonAsync($"/api/assignments/update/{TestDataSeeder.GuidAssignment}",
            new UpdateAssignmentCommand
            {
                Title = create.Title, Description = create.Description, MaxAttempts = create.MaxAttempts,
                DueDate = create.DueDate
            });
        Assert.Equal(HttpStatusCode.Forbidden, updateResponse.StatusCode);
        using var gradebook = await client.GetAsync($"/api/grading/course/{courseId}");
        Assert.Equal(HttpStatusCode.Forbidden, gradebook.StatusCode);
    }

    [Fact]
    public async Task CreateCourse_WithInvalidLengths_ReturnsValidationProblem()
    {
        await AuthenticateAsTeacher(_client);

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

        var response = await _client.PostAsJsonAsync($"{BaseUrl}/create", command);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
