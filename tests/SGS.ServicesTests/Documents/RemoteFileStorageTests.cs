using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SGS.Application;
using SGS.Application.Interfaces;
using SGS.Application.Services.Document.Storage;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.ServicesTests.Documents;

public sealed class RemoteFileStorageTests
{
    private static readonly string StorageId = new('a', 64);
    private static readonly string Reference = "dp-v1:" + StorageId;
    private readonly Mock<IDocumentProcessingClient> _remote = new(MockBehavior.Strict);

    [Fact]
    public async Task UploadReturnsTaggedReferenceAndForwardsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        byte[] bytes = [1, 2, 3];
        _remote.Setup(c => c.UploadAsync(It.Is<Guid>(id => id != Guid.Empty), "lab.pdf", It.IsAny<Stream>(),
                It.Is<CallOptions>(o => o.CancellationToken == token)))
            .Returns(async (Guid id, string name, Stream stream, CallOptions options) =>
            {
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, options.CancellationToken);
                Assert.Equal(bytes, copy.ToArray());
                return new StoredDocument { StorageId = StorageId, FileName = name };
            });
        Assert.Equal(Reference, await new RemoteFileStorageService(_remote.Object).SaveFileAsync("lab.pdf", bytes, token));
        _remote.VerifyAll();
    }

    [Fact]
    public async Task DownloadFlatTextAndDeleteUseTheSameRemoteIdentity()
    {
        using var cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        byte[] bytes = [7, 8, 9];
        _remote.Setup(c => c.DownloadAsync(StorageId, It.IsAny<Stream>(),
                It.Is<CallOptions>(o => o.CancellationToken == token)))
            .Returns(async (string id, Stream stream, CallOptions options) =>
            {
                await stream.WriteAsync(bytes.AsMemory(), options.CancellationToken);
                return new StoredDocument { StorageId = id };
            });
        _remote.Setup(c => c.ExtractLegacyTextAsync(StorageId, It.Is<CallOptions>(o => o.CancellationToken == token)))
            .ReturnsAsync(new ExtractLegacyTextResponse { StorageId = StorageId, Text = "exact flat text\n" });
        _remote.Setup(c => c.DeleteAsync(StorageId, It.Is<CallOptions>(o => o.CancellationToken == token)))
            .ReturnsAsync(new DeleteDocumentResponse { Deleted = false });
        var storage = new RemoteFileStorageService(_remote.Object);
        Assert.Equal(bytes, await storage.GetFileAsync(Reference, token));
        Assert.Equal("exact flat text\n", await storage.GetFileTextAsync(Reference, token));
        await storage.DeleteFileAsync(Reference, token);
        _remote.VerifyAll();
    }

    [Theory]
    [InlineData("legacy_lab.pdf")]
    [InlineData("dp-v1:../outside")]
    [InlineData("dp-v1:")]
    public async Task OldAndMalformedReferencesFailClosed(string reference)
    {
        var storage = new RemoteFileStorageService(_remote.Object);
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.GetFileAsync(reference));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.GetFileTextAsync(reference));
        await Assert.ThrowsAsync<InvalidDataException>(() => storage.DeleteFileAsync(reference));
        _remote.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RemoteUploadFailureIsNotRetriedOrRedirected()
    {
        _remote.Setup(c => c.UploadAsync(It.IsAny<Guid>(), "lab.pdf", It.IsAny<Stream>(), It.IsAny<CallOptions>()))
            .ThrowsAsync(new RpcException(new Status(StatusCode.Unavailable, "Unavailable")));
        await Assert.ThrowsAsync<RpcException>(() => new RemoteFileStorageService(_remote.Object).SaveFileAsync("lab.pdf", [1]));
        _remote.Verify(c => c.UploadAsync(It.IsAny<Guid>(), "lab.pdf", It.IsAny<Stream>(), It.IsAny<CallOptions>()), Times.Once);
    }

    [Fact]
    public void ApplicationRequiresRemoteConfiguration()
    {
        var configuration = new ConfigurationBuilder().Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddApplication(configuration));
    }

    [Fact]
    public void ApplicationResolvesRemoteAdapterWithoutCoreOrAzureReferences()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DocumentProcessingService:Url"] = "https://localhost:7096",
            ["DocumentProcessingService:ApiKey"] = "test-only"
        }).Build();
        var services = new ServiceCollection();
        services.AddApplication(configuration);
        services.AddScoped<IDocumentProcessingClient>(_ => _remote.Object);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.IsType<RemoteFileStorageService>(scope.ServiceProvider.GetRequiredService<IFileStorageService>());
        var references = typeof(RemoteFileStorageService).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(references, a => a.Name is "SGS.DocumentProcessing.Core" or "Azure.Storage.Blobs");
    }
}
