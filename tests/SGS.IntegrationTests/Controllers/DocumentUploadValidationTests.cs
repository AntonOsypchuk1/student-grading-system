using System.Net;
using System.Text.Json;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public sealed class DocumentUploadValidationTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData(null, 0, "No file uploaded.")]
    [InlineData("empty.pdf", 0, "No file uploaded.")]
    [InlineData("work.docx", 1, "Invalid file type. Allowed types are: .pdf")]
    public async Task Upload_InvalidFile_PreservesBadRequestContract(string? fileName, int length, string expectedError)
    {
        await AuthenticateAsStudent(_client);
        using var content = new MultipartFormDataContent();
        content.Add(new StringContent(TestDataSeeder.GuidStudent.ToString()), "UserId");
        content.Add(new StringContent(TestDataSeeder.GuidAssignment.ToString()), "AssignmentId");
        if (fileName is not null)
        {
            content.Add(new ByteArrayContent(new byte[length]), "File", fileName);
        }

        using var response = await _client.PostAsync("/api/documents/upload", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedError, json.RootElement.GetProperty("error").GetString());
    }
}
