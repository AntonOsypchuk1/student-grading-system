using Microsoft.Extensions.Options;
using SGS.API.Extensions.Configurations;
using SGS.Application.Common.Options;
using SGS.Application.Services.Document.Storage;

namespace SGS.IntegrationTests.Storage;

public sealed class StoragePathResolverTests
{
    [Fact]
    public async Task RelocatedApiCanReadAndWriteLegacyStorage()
    {
        string repositoryRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        string apiRoot = Path.Combine(repositoryRoot, "src", "Academic", "SGS.Academic.Api");
        string legacyPath = Path.Combine(repositoryRoot, "SGS.Infrastructure", "FileStorage");
        Directory.CreateDirectory(apiRoot);
        Directory.CreateDirectory(legacyPath);
        try
        {
            File.WriteAllText(Path.Combine(repositoryRoot, "SGS.sln"), "");
            File.WriteAllText(Path.Combine(apiRoot, "SGS.Academic.Api.csproj"), "");
            byte[] expected = [1, 2, 3];
            string existingId = "existing.txt";
            await File.WriteAllBytesAsync(Path.Combine(legacyPath, existingId), expected);

            string resolved = StoragePathResolver.Resolve("SGS.Infrastructure/FileStorage", apiRoot);
            Assert.Equal(legacyPath, resolved);
            var storage = new DiskFileStorageService(Options.Create(new StorageOptions { BasePath = resolved }));
            Assert.Equal(expected, await storage.GetFileAsync(existingId));

            string newId = await storage.SaveFileAsync("new.txt", expected);
            Assert.Equal(expected, await File.ReadAllBytesAsync(Path.Combine(legacyPath, newId)));
            await storage.DeleteFileAsync(newId);
            Assert.False(File.Exists(Path.Combine(legacyPath, newId)));
            Assert.True(File.Exists(Path.Combine(legacyPath, existingId)));
        }
        finally
        {
            Directory.Delete(repositoryRoot, recursive: true);
        }
    }

    [Fact]
    public void ExplicitAbsolutePathIsNotRebased()
    {
        string absolute = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Assert.Equal(Path.GetFullPath(absolute), StoragePathResolver.Resolve(absolute, Path.GetTempPath()));
    }

    [Fact]
    public void PublishedApplicationKeepsLegacyRelativeConfiguration()
    {
        const string Relative = "FileStorage";
        string publishedRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Assert.Equal(Relative, StoragePathResolver.Resolve(Relative, publishedRoot));
    }
}
