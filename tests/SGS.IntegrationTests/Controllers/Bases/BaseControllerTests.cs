using System.Net.Http.Headers;
using System.Net.Http.Json;
using SGS.API.DTOs;
using SGS.Application.DTOs;

namespace SGS.IntegrationTests.Controllers.Bases;

public class BaseControllerTests : IClassFixture<CustomWebApplicationFactory<Program>>
{
    protected const string TeacherEmail = "teacher1@example.com";
    protected const string StudentEmail = "student1@example.com";
    protected const string UserPassword = "Password123!";

    protected Task AuthenticateAsTeacher(HttpClient client) => AuthenticateAsync(client, TeacherEmail);

    protected Task AuthenticateAsStudent(HttpClient client) => AuthenticateAsync(client, StudentEmail);

    private static async Task AuthenticateAsync(HttpClient client, string email)
    {
        var loginDto = new LoginDto { Email = email, Password = UserPassword };
        using var loginResponse = await client.PostAsJsonAsync("/api/auth/login", loginDto);
        loginResponse.EnsureSuccessStatusCode();

        var authResponse = await loginResponse.Content.ReadFromJsonAsync<AuthResponseDto>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authResponse!.Token);
    }
}
