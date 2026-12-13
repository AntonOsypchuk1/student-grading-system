using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using SGS.Application.DTOs;
using SGS.IntegrationTests.Controllers.Bases;
using SGS.IntegrationTests.TestData;

namespace SGS.IntegrationTests.Controllers;

public class DocumentControllerTests(CustomWebApplicationFactory<Program> factory) : BaseControllerTests
{
    private readonly HttpClient _client = factory.CreateClient();
    
    private const string BaseUrl = "/api/documents";

    [Fact]
    public async Task UploadDocument_ReturnsDocumentDto()
    {
        await AuthenticateAsStudent(_client);

        // Arrange
        var multipartContent = new MultipartFormDataContent();

        byte[] fileBytes = "Test file content"u8.ToArray();
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");

        multipartContent.Add(fileContent, "File", "test.pdf");
        multipartContent.Add(new StringContent(TestDataSeeder.GuidStudent.ToString()), "UserId");
        multipartContent.Add(new StringContent(TestDataSeeder.GuidAssignment.ToString()), "AssignmentId");

        // Act
        var response = await _client.PostAsync($"{BaseUrl}/upload", multipartContent);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var documentDto = await response.Content.ReadFromJsonAsync<DocumentDto>();
        Assert.NotNull(documentDto);
        Assert.NotEqual(Guid.Empty, documentDto!.Id);
        Assert.StartsWith("dp-v1:", documentDto.FilePath);
        Assert.Equal(70, documentDto.FilePath.Length);
        
        // Check if uploaded time is within a reasonable window
        var now = DateTime.UtcNow;
        double timeDifference = Math.Abs((now - documentDto.UploadedAt).TotalSeconds);
        Assert.True(timeDifference < 10, "Document upload timestamp should be close to current time");

        using var download = await _client.GetAsync($"{BaseUrl}/{documentDto.Id}/download");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(fileBytes, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);

        using var deletion = await _client.DeleteAsync($"{BaseUrl}/{documentDto.Id}");
        Assert.Equal(HttpStatusCode.OK, deletion.StatusCode);
        using var missing = await _client.GetAsync($"{BaseUrl}/{documentDto.Id}/download");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
    
    [Fact]
    public async Task GetDocumentById_WithValidId_ReturnsDocument()
    {
        await AuthenticateAsStudent(_client);
        
        // Act
        var response = await _client.GetAsync($"{BaseUrl}/{TestDataSeeder.GuidDocument}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var document = await response.Content.ReadFromJsonAsync<DocumentDto>();
        Assert.NotNull(document);
        Assert.Equal(TestDataSeeder.GuidDocument, document!.Id);
        Assert.Equal(TestDataSeeder.Document.FileName, document.FileName);
    }
    
    [Fact]
    public async Task GetDocumentsByAssignment_ReturnsDocuments()
    {
        await AuthenticateAsStudent(_client);
        
        // Act
        var response = await _client.GetAsync($"{BaseUrl}/assignment/{TestDataSeeder.GuidAssignment}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var documents = await response.Content.ReadFromJsonAsync<IEnumerable<DocumentDto>>();
        Assert.NotNull(documents);
        Assert.Contains(documents!, d => d.Id == TestDataSeeder.GuidDocument);
    }
    
    [Fact]
    public async Task GetDocumentsByUser_ReturnsDocuments()
    {
        await AuthenticateAsStudent(_client);
        
        // Act
        var response = await _client.GetAsync($"{BaseUrl}/user/{TestDataSeeder.GuidStudent}");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var documents = await response.Content.ReadFromJsonAsync<IEnumerable<DocumentDto>>();
        Assert.NotNull(documents);
        Assert.Contains(documents!, d => d.Id == TestDataSeeder.GuidDocument);
    }
}