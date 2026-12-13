using System.Security.Cryptography;
using System.Text;
using Google.Protobuf;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Services.Processing;
using Core = SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessingTests;

public sealed class DocumentProcessingGrpcTests : IDisposable
{
    private const string TestKey = "document-test-key";
    private readonly DirectoryInfo _volume = Directory.CreateTempSubdirectory("sgs-document-tests-");

    [Fact]
    public async Task UploadDownloadAndDeleteSurviveRestartAndRetry()
    {
        byte[] bytes = new byte[DocumentTransferLimits.MaxChunkBytes + 9];
        Random.Shared.NextBytes(bytes);
        Guid requestId = Guid.NewGuid();
        StoredDocument first;
        using (var factory = Factory())
        using (var channel = Channel(factory))
        {
            var client = Client(channel);
            first = await Upload(client, requestId, "submission.pdf", bytes);
            Assert.Equal(Hash(bytes), first.Sha256);
            Assert.Equal(bytes.LongLength, first.SizeBytes);
            Assert.Equal(first, await Upload(client, requestId, "submission.pdf", bytes));
            await Fails(StatusCode.AlreadyExists, () => Upload(client, requestId, "different.pdf", bytes));
            await Fails(StatusCode.AlreadyExists, () => Upload(client, requestId, "submission.pdf", [1, 2, 3]));
        }

        using (var factory = Factory())
        using (var channel = Channel(factory))
        {
            var client = Client(channel);
            Assert.Equal(first, await Upload(client, requestId, "submission.pdf", bytes));
            using var destination = new MemoryStream();
            Assert.Equal(first, await client.DownloadAsync(first.StorageId, destination, Options()));
            Assert.Equal(bytes, destination.ToArray());
            Assert.True((await client.DeleteAsync(first.StorageId, Options())).Deleted);
            Assert.False((await client.DeleteAsync(first.StorageId, Options())).Deleted);
            using var missing = new MemoryStream();
            await Fails(StatusCode.NotFound, () => client.DownloadAsync(first.StorageId, missing, Options()));
        }
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_volume.FullName, "documents")));
    }

    [Fact]
    public async Task NativePdfSnapshotPreservesTheCoreContextAndIsReusable()
    {
        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "lab1.pdf"));
        StoredDocument stored;
        ExtractionSnapshot snapshot;
        using (var factory = Factory())
        using (var channel = Channel(factory))
        {
            var client = Client(channel);
            stored = await Upload(client, Guid.NewGuid(), "lab1.pdf", bytes);
            var request = new ExtractDocumentRequest { StorageId = stored.StorageId, Mode = DocumentExtractionMode.Native };
            snapshot = await client.ExtractAsync(request, Options());
            var processor = factory.Services.GetRequiredService<IDocumentProcessor>();
            var expected = GradingTextInputBuilder.Build((await processor.ProcessAsync("lab1.pdf", bytes)).Document);
            Assert.Null(expected.Failure);
            Assert.False(snapshot.HasFailure);
            Assert.Equal(expected.Text, snapshot.CanonicalText);
            Assert.Equal(Hash(Encoding.UTF8.GetBytes(expected.Text)), snapshot.ContextSha256);
            Assert.Equal(stored.Sha256, snapshot.SourceSha256);
            Assert.Equal(expected.PageCount, snapshot.PageCount);
            Assert.Equal(DocumentProcessing.Contracts.Protos.DocumentFormat.Pdf, snapshot.Format);
            Assert.NotEmpty(snapshot.Blocks);
            Assert.NotEmpty(snapshot.Chunks);
            Assert.Equal(snapshot, await client.ExtractAsync(request, Options()));
        }
        // A new process-equivalent host cannot re-run extraction: it must use persisted data.
        var neverCalled = new StubProcessor(failOnCall: true);
        using (var factory = Factory(neverCalled))
        using (var channel = Channel(factory))
        {
            var client = Client(channel);
            Assert.Equal(snapshot, await client.GetExtractionAsync(new GetExtractionRequest
            { StorageId = stored.StorageId, SnapshotId = snapshot.SnapshotId }, Options()));
            Assert.Equal(snapshot, await client.ExtractAsync(new ExtractDocumentRequest
            { StorageId = stored.StorageId, Mode = DocumentExtractionMode.Native }, Options()));
            var other = await Upload(client, Guid.NewGuid(), "other.pdf", bytes);
            await Fails(StatusCode.NotFound, () => client.GetExtractionAsync(new GetExtractionRequest
            { StorageId = other.StorageId, SnapshotId = snapshot.SnapshotId }, Options()));
            Assert.True((await client.DeleteAsync(stored.StorageId, Options())).Deleted);
            await Fails(StatusCode.NotFound, () => client.GetExtractionAsync(new GetExtractionRequest
            { StorageId = stored.StorageId, SnapshotId = snapshot.SnapshotId }, Options()));
        }
        Assert.Equal(0, neverCalled.Calls);
        Assert.False(Directory.Exists(Path.Combine(_volume.FullName, "documents", stored.StorageId)));
    }

    [Fact]
    public async Task LegacyPdfTextPreservesTheExistingExtractorOutput()
    {
        using var factory = Factory();
        using var channel = Channel(factory);
        var client = Client(channel);
        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "lab1.pdf"));
        var stored = await Upload(client, Guid.NewGuid(), "lab1.pdf", bytes);
        string expected = await factory.Services.GetRequiredService<IDocumentTextExtractionManager>()
            .ExtractTextAsync("lab1.pdf", bytes);
        var response = await client.ExtractLegacyTextAsync(stored.StorageId, Options());
        Assert.False(string.IsNullOrWhiteSpace(expected));
        Assert.Equal(expected, response.Text);
        Assert.Equal(stored.StorageId, response.StorageId);
        Assert.Equal(stored.Sha256, response.SourceSha256);
        Assert.Equal(Hash(Encoding.UTF8.GetBytes(expected)), response.TextSha256);
        var snapshot = await client.ExtractAsync(new ExtractDocumentRequest
        { StorageId = stored.StorageId, Mode = DocumentExtractionMode.Native }, Options());
        Assert.NotEqual(response.Text, snapshot.CanonicalText);
    }

    [Fact]
    public async Task UnreadableExtractionHasNoCanonicalContextAndModesAndRevisionsDoNotCollide()
    {
        var processor = new StubProcessor();
        StoredDocument stored;
        ExtractionSnapshot first;
        using (var factory = Factory(processor))
        using (var channel = Channel(factory))
        {
            var client = Client(channel);
            stored = await Upload(client, Guid.NewGuid(), "sample.pdf", [1, 2, 3]);
            first = await client.ExtractAsync(new ExtractDocumentRequest
            { StorageId = stored.StorageId, Mode = DocumentExtractionMode.Native }, Options());
            Assert.Equal(DocumentExtractionStatus.Unreadable, first.Status);
            Assert.True(first.HasFailure);
            Assert.False(first.HasContextSha256);
            Assert.Empty(first.CanonicalText);
            var ocr = await client.ExtractAsync(new ExtractDocumentRequest
            { StorageId = stored.StorageId, Mode = DocumentExtractionMode.Ocr }, Options());
            Assert.NotEqual(first.SnapshotId, ocr.SnapshotId);
            Assert.Equal(2, processor.Calls);
        }
        using (var factory = Factory(processor, "2"))
        using (var channel = Channel(factory))
        {
            var client = Client(channel);
            var next = await client.ExtractAsync(new ExtractDocumentRequest
            { StorageId = stored.StorageId, Mode = DocumentExtractionMode.Native }, Options());
            Assert.NotEqual(first.ExtractionProfile, next.ExtractionProfile);
            Assert.NotEqual(first.SnapshotId, next.SnapshotId);
            Assert.Equal(3, processor.Calls);
            Assert.Equal(first, await client.GetExtractionAsync(new GetExtractionRequest
            { StorageId = stored.StorageId, SnapshotId = first.SnapshotId }, Options()));
        }
    }

    [Fact]
    public async Task EveryRpcRequiresAuthenticationAndRejectsUnsafeIds()
    {
        using var factory = Factory();
        using var channel = Channel(factory);
        var client = Client(channel);
        var noKey = new CallOptions(deadline: DateTime.UtcNow.AddMinutes(1));
        await Fails(StatusCode.Unauthenticated, () => client.DeleteAsync("../outside", noKey));
        await Fails(StatusCode.Unauthenticated, () => client.ExtractAsync(new(), noKey));
        await Fails(StatusCode.Unauthenticated, () => client.GetExtractionAsync(new(), noKey));
        await Fails(StatusCode.Unauthenticated, () => client.ExtractLegacyTextAsync("missing", noKey));
        using var destination = new MemoryStream();
        await Fails(StatusCode.Unauthenticated, () => client.DownloadAsync("missing", destination, noKey));
        // A raw streaming call must also reject unauthorized callers before opening storage.
        var grpc = new DocumentProcessingRpc.DocumentProcessingRpcClient(channel);
        using var upload = grpc.Upload(noKey);
        await Fails(StatusCode.Unauthenticated, () => FinishUpload(upload, []));
        await Fails(StatusCode.InvalidArgument, () => client.DeleteAsync("../outside", Options()));
        await Fails(StatusCode.InvalidArgument, () => client.ExtractAsync(new(), Options()));
        using var unsafeUpload = grpc.Upload(Options());
        var unsafeHeader = Header();
        unsafeHeader.Header.FileName = "../outside.pdf";
        await Fails(StatusCode.InvalidArgument, () => FinishUpload(unsafeUpload, [unsafeHeader]));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_volume.FullName, "documents")));
    }

    [Fact]
    public async Task RawCallsRequireBoundedDeadlineAndTypedClientSuppliesIt()
    {
        using var factory = Factory();
        using var channel = Channel(factory);
        var grpc = new DocumentProcessingRpc.DocumentProcessingRpcClient(channel);
        var headers = new Metadata { { "x-api-key", TestKey } };
        var request = new DeleteDocumentRequest { StorageId = new string('a', 64) };
        await Fails(StatusCode.InvalidArgument, async () =>
        {
            using var call = grpc.DeleteAsync(request, new CallOptions(headers));
            await call.ResponseAsync;
        });
        var result = await Client(channel).DeleteAsync(request.StorageId, new CallOptions(headers));
        Assert.False(result.Deleted);
    }

    [Fact]
    public async Task RawUploadsRejectEmptyAndOversizedFramesWithoutPublishing()
    {
        using var factory = Factory();
        using var channel = Channel(factory);
        var grpc = new DocumentProcessingRpc.DocumentProcessingRpcClient(channel);
        await RejectUpload(grpc, [], StatusCode.InvalidArgument);
        await RejectUpload(grpc, [new UploadDocumentFrame
        { Data = ByteString.CopyFrom(new byte[DocumentTransferLimits.MaxChunkBytes + 1]) }], StatusCode.InvalidArgument);
        // Check the cumulative cap independently of per-frame validation. An early
        // server rejection can be observed on either WriteAsync or ResponseAsync.
        using var call = grpc.Upload(Options());
        var frame = new UploadDocumentFrame { Data = ByteString.CopyFrom(new byte[DocumentTransferLimits.MaxChunkBytes]) };
        await Fails(StatusCode.ResourceExhausted, () => FinishUpload(call,
            new[] { Header() }.Concat(Enumerable.Repeat(frame,
                DocumentTransferLimits.MaxDocumentBytes / DocumentTransferLimits.MaxChunkBytes + 1))));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_volume.FullName, "documents")));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_volume.FullName, "staging")));
    }

    [Fact]
    public async Task StorageIntegrityAndPdfOnlyExtractionAreEnforced()
    {
        using var factory = Factory();
        using var channel = Channel(factory);
        var client = Client(channel);
        var text = await Upload(client, Guid.NewGuid(), "sample.txt", [1, 2, 3]);
        await Fails(StatusCode.InvalidArgument, () => client.ExtractAsync(new ExtractDocumentRequest
        { StorageId = text.StorageId, Mode = DocumentExtractionMode.Native }, Options()));
        var pdf = await Upload(client, Guid.NewGuid(), "sample.pdf", [1, 2, 3]);
        await File.WriteAllBytesAsync(Path.Combine(_volume.FullName, "documents", pdf.StorageId, "original.bin"), [3, 2, 1]);
        using var destination = new MemoryStream();
        await Fails(StatusCode.DataLoss, () => client.DownloadAsync(pdf.StorageId, destination, Options()));
        await Fails(StatusCode.DataLoss, () => client.ExtractLegacyTextAsync(pdf.StorageId, Options()));
        Assert.Equal(0L, destination.Length);
    }

    private WebApplicationFactory<Program> Factory(IDocumentProcessor? processor = null, string revision = "1") =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Auth:ApiKey", TestKey);
            builder.UseSetting("DocumentStorage:RootPath", _volume.FullName);
            builder.UseSetting("DocumentProcessing:ProfileRevision", revision);
            if (processor is not null)
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IDocumentProcessor>();
                    services.AddSingleton<IDocumentProcessor>(processor);
                });
            }
        });

    private static GrpcChannel Channel(WebApplicationFactory<Program> factory) =>
        GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions
        {
            HttpHandler = factory.Server.CreateHandler(),
            MaxReceiveMessageSize = DocumentTransferLimits.MaxSnapshotMessageBytes,
            MaxSendMessageSize = DocumentTransferLimits.MaxFrameMessageBytes
        });

    private static DocumentProcessingClient Client(GrpcChannel channel) =>
        new(new DocumentProcessingRpc.DocumentProcessingRpcClient(channel));

    private static CallOptions Options() => new(new Metadata { { "x-api-key", TestKey } },
        deadline: DateTime.UtcNow.AddMinutes(2));

    private static async Task<StoredDocument> Upload(IDocumentProcessingClient client, Guid id, string name, byte[] bytes)
    {
        using var source = new MemoryStream(bytes);
        return await client.UploadAsync(id, name, source, Options());
    }

    private static async Task Fails(StatusCode code, Func<Task> action) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<RpcException>(action)).StatusCode);

    private static UploadDocumentFrame Header() => new()
    { Header = new UploadDocumentHeader { RequestId = Guid.NewGuid().ToString("N"), FileName = "sample.pdf" } };

    private static async Task RejectUpload(DocumentProcessingRpc.DocumentProcessingRpcClient client,
        UploadDocumentFrame[] frames, StatusCode status)
    {
        using var call = client.Upload(Options());
        await Fails(status, () => FinishUpload(call, new[] { Header() }.Concat(frames)));
    }

    private static async Task FinishUpload(AsyncClientStreamingCall<UploadDocumentFrame, StoredDocument> call,
        IEnumerable<UploadDocumentFrame> frames)
    {
        try
        {
            foreach (var frame in frames)
            {
                await call.RequestStream.WriteAsync(frame);
            }
            await call.RequestStream.CompleteAsync();
        }
        catch (Exception ex) when (ex is RpcException or InvalidOperationException)
        {
            // A rejected stream may fail a pending write. Assert the final RPC status instead.
        }
        await call.ResponseAsync;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    public void Dispose() => _volume.Delete(recursive: true);

    private sealed class StubProcessor(bool failOnCall = false) : IDocumentProcessor
    {
        public int Calls { get; private set; }

        public Task<Core.DocumentProcessingResult> ProcessAsync(string fileName, byte[] fileBytes,
            ChunkingOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (failOnCall) throw new InvalidOperationException("Snapshot should have been reused.");
            return Task.FromResult(new Core.DocumentProcessingResult(new Core.ExtractedDocument("test-document",
                Core.DocumentFormat.Pdf, [new Core.DocumentSource("page", 1, "", Core.SourceExtractionStatus.EmptyOrUnreadable)],
                [], Core.ExtractionStatus.Unreadable, ["No readable text."]), []));
        }

        public Task<Core.DocumentProcessingResult> ProcessWithOcrAsync(string fileName, byte[] fileBytes,
            ChunkingOptions? options = null, CancellationToken cancellationToken = default) =>
            ProcessAsync(fileName, fileBytes, options, cancellationToken);
    }
}
