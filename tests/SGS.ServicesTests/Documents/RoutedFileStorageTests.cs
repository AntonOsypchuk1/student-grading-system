using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SGS.Application;
using SGS.Application.Extensions;
using SGS.Application.Interfaces;
using SGS.Application.Services.Document.Storage;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.DocumentProcessing.Interfaces;

namespace SGS.ServicesTests.Documents;

public sealed class RoutedFileStorageTests
{
    private static readonly string StorageId = new('a', 64);
    private static readonly string RemoteReference = "dp-v1:" + StorageId;
    private readonly Mock<IFileStorageService> _legacy = new(MockBehavior.Strict);
    private readonly Mock<IDocumentProcessingClient> _remote = new(MockBehavior.Strict);
    private readonly Mock<IDocumentTextExtractionManager> _extractor = new(MockBehavior.Strict);

    [Fact]
    public async Task NewRemoteUploadUsesTaggedReferenceAndForwardsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        byte[] bytes = [1, 2, 3];
        _remote.Setup(client => client.UploadAsync(It.Is<Guid>(id => id != Guid.Empty), "lab.pdf",
                It.IsAny<Stream>(), It.Is<CallOptions>(options => options.CancellationToken == token)))
            .Returns(async (Guid id, string name, Stream stream, CallOptions options) =>
            {
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, options.CancellationToken);
                Assert.Equal(bytes, copy.ToArray());
                return new StoredDocument { StorageId = StorageId, FileName = name };
            });
        var storage = new RoutedFileStorageService(_legacy.Object, _remote.Object, true);
        Assert.Equal(RemoteReference, await storage.SaveFileAsync("lab.pdf", bytes, token));
        _remote.VerifyAll();
        _legacy.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingLegacyKeysKeepTheirOriginalStoreAndFlatExtractor(bool useRemote)
    {
        const string key = "existing_lab.pdf";
        byte[] bytes = [4, 5, 6];
        var token = CancellationToken.None;
        _legacy.Setup(storage => storage.GetFileAsync(key, token)).ReturnsAsync(bytes);
        _legacy.Setup(storage => storage.DeleteFileAsync(key, token)).Returns(Task.CompletedTask);
        _extractor.Setup(extractor => extractor.ExtractTextAsync(key, bytes, token)).ReturnsAsync("legacy text\n");
        var storage = new RoutedFileStorageService(_legacy.Object, _remote.Object, useRemote);
        Assert.Equal(bytes, await storage.GetFileAsync(key, token));
        Assert.Equal("legacy text\n", await storage.GetFileTextAsync(key, _extractor.Object, token));
        await storage.DeleteFileAsync(key, token);
        _legacy.VerifyAll();
        _extractor.VerifyAll();
        _remote.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TaggedDocumentsUseRemoteReadsTextAndDeleteEvenAfterWriteRollback(bool useRemote)
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        byte[] bytes = [7, 8, 9];
        _remote.Setup(client => client.DownloadAsync(StorageId, It.IsAny<Stream>(),
                It.Is<CallOptions>(options => options.CancellationToken == token)))
            .Returns(async (string id, Stream stream, CallOptions options) =>
            {
                await stream.WriteAsync(bytes.AsMemory(), options.CancellationToken);
                return new StoredDocument { StorageId = id };
            });
        _remote.Setup(client => client.ExtractLegacyTextAsync(StorageId,
                It.Is<CallOptions>(options => options.CancellationToken == token)))
            .ReturnsAsync(new ExtractLegacyTextResponse { StorageId = StorageId, Text = "exact flat text\n" });
        _remote.Setup(client => client.DeleteAsync(StorageId,
                It.Is<CallOptions>(options => options.CancellationToken == token)))
            .ReturnsAsync(new DeleteDocumentResponse { Deleted = false });
        var storage = new RoutedFileStorageService(_legacy.Object, _remote.Object, useRemote);
        Assert.Equal(bytes, await storage.GetFileAsync(RemoteReference, token));
        Assert.Equal("exact flat text\n", await storage.GetFileTextAsync(RemoteReference, _extractor.Object, token));
        await storage.DeleteFileAsync(RemoteReference, token);
        _remote.VerifyAll();
        _legacy.VerifyNoOtherCalls();
        _extractor.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task FailedOrUnconfiguredRemoteOperationsNeverFallBackToLegacyStorage()
    {
        var unavailable = new RoutedFileStorageService(_legacy.Object, null, false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => unavailable.GetFileAsync(RemoteReference));
        await Assert.ThrowsAsync<InvalidOperationException>(() => unavailable.GetFileTextAsync(RemoteReference, _extractor.Object));
        await Assert.ThrowsAsync<InvalidDataException>(() => unavailable.GetFileAsync("dp-v1:../outside"));
        await Assert.ThrowsAsync<InvalidDataException>(() => unavailable.DeleteFileAsync("dp-v1:../outside"));
        await Assert.ThrowsAsync<InvalidDataException>(() => unavailable.GetFileTextAsync("dp-v1:../outside", _extractor.Object));

        _remote.Setup(client => client.UploadAsync(It.IsAny<Guid>(), "lab.pdf", It.IsAny<Stream>(), It.IsAny<CallOptions>()))
            .ThrowsAsync(new RpcException(new Status(StatusCode.Unavailable, "Unavailable")));
        var storage = new RoutedFileStorageService(_legacy.Object, _remote.Object, true);
        await Assert.ThrowsAsync<RpcException>(() => storage.SaveFileAsync("lab.pdf", [1]));
        _legacy.VerifyNoOtherCalls();
        _extractor.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DisabledRemoteWritesStillUseLegacyUpload()
    {
        byte[] bytes = [1, 2];
        _legacy.Setup(storage => storage.SaveFileAsync("lab.pdf", bytes, CancellationToken.None))
            .ReturnsAsync("legacy_lab.pdf");
        var storage = new RoutedFileStorageService(_legacy.Object, _remote.Object, false);
        Assert.Equal("legacy_lab.pdf", await storage.SaveFileAsync("lab.pdf", bytes));
        _legacy.VerifyAll();
        _remote.VerifyNoOtherCalls();
    }

    [Fact]
    public void RemoteWriteConfigurationRequiresAnAuthenticatedHttpsEndpoint()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DocumentProcessingService:UseForNewUploads"] = "true",
            ["DocumentProcessingService:Url"] = "http://localhost:7096",
            ["DocumentProcessingService:ApiKey"] = "test-only"
        }).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddApplication(configuration));
    }

    [Fact]
    public async Task DefaultApplicationRegistrationKeepsLocalDiskStorageWorking()
    {
        var directory = Directory.CreateTempSubdirectory("sgs-storage-router-");
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Storage:Provider"] = "Disk", ["Storage:BasePath"] = directory.FullName
            }).Build();
            var services = new ServiceCollection();
            services.AddApplication(configuration);
            using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
            using var scope = provider.CreateScope();
            var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
            Assert.IsType<RoutedFileStorageService>(storage);
            byte[] bytes = [1, 2, 3];
            string key = await storage.SaveFileAsync("lab.pdf", bytes);
            Assert.EndsWith("_lab.pdf", key);
            Assert.Equal(bytes, await storage.GetFileAsync(key));
            await storage.DeleteFileAsync(key);
            Assert.Empty(directory.EnumerateFiles());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
