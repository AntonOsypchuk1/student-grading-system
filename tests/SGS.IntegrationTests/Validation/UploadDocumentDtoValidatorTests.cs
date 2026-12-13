using Microsoft.AspNetCore.Http;
using SGS.API.DTOs;
using SGS.API.Validation.Document;

namespace SGS.IntegrationTests.Validation;

public sealed class UploadDocumentDtoValidatorTests
{
    [Theory]
    [InlineData(null, 0, "No file uploaded.")]
    [InlineData("empty.txt", 0, "No file uploaded.")]
    [InlineData("large.txt", 10 * 1024 * 1024 + 1, "File size exceeds limit of 10MB.")]
    [InlineData("work.docx", 1, "Invalid file type. Allowed types are: .pdf")]
    [InlineData("work", 1, "Invalid file type. Allowed types are: .pdf")]
    [InlineData("work.pdf", 1, null)]
    [InlineData("work.PDF", 10 * 1024 * 1024, null)]
    public void Validate_PreservesFileRestrictionsAndFirstFailure(string? fileName, int length, string? expectedError)
    {
        var request = new UploadDocumentDto
        {
            File = fileName is null ? null : new FormFile(Stream.Null, 0, length, "File", fileName)
        };

        var result = new UploadDocumentDtoValidator().Validate(request);

        if (expectedError is null)
        {
            Assert.True(result.IsValid);
        }
        else
        {
            Assert.Equal(expectedError, Assert.Single(result.Errors).ErrorMessage);
        }
    }
}
