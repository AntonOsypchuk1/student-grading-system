using System.Security.Cryptography;
using Google.Protobuf;
using Grpc.Core;
using Moq;
using SGS.DocumentProcessing.Client;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.ServicesTests.Documents;

public sealed class DocumentProcessingContractTests
{
    [Fact]
    public void ContractAssemblyOwnsBothStreamingRoles()
    {
        var assembly = typeof(StoredDocument).Assembly;
        Assert.Equal("SGS.DocumentProcessing.Contracts", assembly.GetName().Name);
        Assert.Same(assembly, typeof(DocumentProcessingRpc.DocumentProcessingRpcClient).Assembly);
        Assert.Same(assembly, typeof(DocumentProcessingRpc.DocumentProcessingRpcBase).Assembly);
        var descriptor = DocumentProcessingRpc.Descriptor;
        Assert.Equal("documentprocessing.v1.DocumentProcessingRpc", descriptor.FullName);
        var upload = Assert.Single(descriptor.Methods, m => m.Name == "Upload");
        Assert.True(upload.IsClientStreaming);
        Assert.False(upload.IsServerStreaming);
        var download = Assert.Single(descriptor.Methods, m => m.Name == "Download");
        Assert.True(download.IsServerStreaming);
        Assert.False(download.IsClientStreaming);
        Assert.All(descriptor.Methods.Where(m => m.Name is not ("Upload" or "Download")), m =>
        {
            Assert.False(m.IsClientStreaming);
            Assert.False(m.IsServerStreaming);
        });
        Assert.DoesNotContain(typeof(DocumentProcessingClient).Assembly.GetReferencedAssemblies(),
            a => a.Name!.StartsWith("SGS.", StringComparison.Ordinal) && a.Name != "SGS.DocumentProcessing.Contracts");
    }

    [Fact]
    public void SnapshotRoundTripPreservesUnpagedProvenanceAndOptionalFields()
    {
        const string text = "[SGS evidence v2]\n\nПривіт 🌍";
        var snapshot = new ExtractionSnapshot
        {
            SnapshotId = "snapshot-id", StorageId = "storage-id", DocumentId = "document-id",
            SourceSha256 = Hash([1, 2, 3]), ExtractionProfile = "test-profile", EvidenceFormat = "sgs-structured-v2",
            Status = DocumentExtractionStatus.Partial, Mode = DocumentExtractionMode.Native,
            Format = DocumentProcessing.Contracts.Protos.DocumentFormat.Text, CanonicalText = text,
            ContextSha256 = Hash(System.Text.Encoding.UTF8.GetBytes(text)),
            Sources = { new DocumentSource { SourceId = "body", Text = "Привіт 🌍", Status = DocumentSourceStatus.Extracted } },
            Blocks = { new DocumentBlock { BlockId = "b1", SourceId = "body", Text = "Привіт 🌍", Kind = DocumentBlockKind.Paragraph } },
            Chunks = { new DocumentChunk { ChunkId = "c1", Text = "Привіт 🌍", Sources = { new SourceSpan
            { BlockId = "b1", SourceId = "body", Length = "Привіт 🌍".Length } } } },
            Warnings = { "partial extraction" }
        };
        var restored = ExtractionSnapshot.Parser.ParseFrom(snapshot.ToByteArray());
        Assert.Equal(snapshot, restored);
        Assert.Equal(0, restored.PageCount);
        Assert.False(restored.Sources[0].HasPageNumber);
        Assert.False(restored.Chunks[0].Sources[0].HasPageNumber);
        Assert.False(restored.Blocks[0].HasSectionPath);
        Assert.False(restored.HasFailure);
        Assert.True(restored.HasContextSha256);
        Assert.Equal(9, restored.Chunks[0].Sources[0].Length);

        restored.Failure = "No usable context";
        restored.CanonicalText = "";
        restored.ClearContextSha256();
        var failed = ExtractionSnapshot.Parser.ParseFrom(restored.ToByteArray());
        Assert.True(failed.HasFailure);
        Assert.False(failed.HasContextSha256);
    }

    [Fact]
    public async Task UploadUsesBoundedFramesAndPreservesCallOptions()
    {
        byte[] bytes = new byte[DocumentTransferLimits.MaxChunkBytes + 3];
        bytes[^1] = 42;
        var metadata = MetadataFor(bytes);
        var frames = new List<UploadDocumentFrame>();
        var writer = new Mock<IClientStreamWriter<UploadDocumentFrame>>(MockBehavior.Strict);
        writer.Setup(w => w.WriteAsync(It.IsAny<UploadDocumentFrame>()))
            .Callback<UploadDocumentFrame>(frame => frames.Add(frame.Clone())).Returns(Task.CompletedTask);
        writer.Setup(w => w.CompleteAsync()).Returns(Task.CompletedTask);
        var grpc = new Mock<DocumentProcessingRpc.DocumentProcessingRpcClient>(MockBehavior.Strict);
        using var cts = new CancellationTokenSource();
        var options = new CallOptions(deadline: DateTime.UtcNow.AddMinutes(1), cancellationToken: cts.Token);
        grpc.Setup(c => c.Upload(It.Is<CallOptions>(o => o.Deadline == options.Deadline && o.CancellationToken == cts.Token)))
            .Returns(new AsyncClientStreamingCall<UploadDocumentFrame, StoredDocument>(writer.Object,
                Task.FromResult(metadata), Task.FromResult(new Metadata()), () => Status.DefaultSuccess,
                () => new Metadata(), () => { }));
        using var stream = new MemoryStream(bytes);
        var requestId = Guid.NewGuid();
        var result = await new DocumentProcessingClient(grpc.Object).UploadAsync(requestId, "sample.txt", stream, options);

        Assert.Equal(metadata, result);
        Assert.Equal(3, frames.Count);
        Assert.Equal(requestId.ToString("N"), frames[0].Header.RequestId);
        Assert.Equal("sample.txt", frames[0].Header.FileName);
        Assert.Equal(DocumentTransferLimits.MaxChunkBytes, frames[1].Data.Length);
        Assert.Equal(3, frames[2].Data.Length);
        Assert.Equal(bytes, frames.Skip(1).SelectMany(f => f.Data.ToByteArray()).ToArray());
        Assert.True(stream.CanRead);
        writer.Verify(w => w.CompleteAsync(), Times.Once);
        grpc.VerifyAll();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DownloadVerifiesOriginalBytesAndRejectsCorruption(bool corrupt)
    {
        byte[] original = [1, 2, 3];
        byte[] received = corrupt ? [1, 2, 4] : original;
        var metadata = MetadataFor(original);
        var reader = new FrameReader([
            new DownloadDocumentFrame { Document = metadata },
            new DownloadDocumentFrame { Data = ByteString.CopyFrom(received) }
        ]);
        var grpc = new Mock<DocumentProcessingRpc.DocumentProcessingRpcClient>(MockBehavior.Strict);
        grpc.Setup(c => c.Download(It.Is<DownloadDocumentRequest>(r => r.StorageId == metadata.StorageId), It.IsAny<CallOptions>()))
            .Returns(new AsyncServerStreamingCall<DownloadDocumentFrame>(reader, Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess, () => new Metadata(), () => { }));
        using var destination = new MemoryStream();
        var client = new DocumentProcessingClient(grpc.Object);
        if (corrupt)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(metadata.StorageId, destination));
        }
        else
        {
            Assert.Equal(metadata, await client.DownloadAsync(metadata.StorageId, destination));
            Assert.Equal(original, destination.ToArray());
        }
        Assert.True(destination.CanWrite);
        grpc.VerifyAll();
    }

    [Fact]
    public async Task DownloadRejectsMissingMetadataBeforeWriting()
    {
        var grpc = new Mock<DocumentProcessingRpc.DocumentProcessingRpcClient>(MockBehavior.Strict);
        var reader = new FrameReader([new DownloadDocumentFrame { Data = ByteString.CopyFromUtf8("unexpected") }]);
        grpc.Setup(c => c.Download(It.IsAny<DownloadDocumentRequest>(), It.IsAny<CallOptions>()))
            .Returns(new AsyncServerStreamingCall<DownloadDocumentFrame>(reader, Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess, () => new Metadata(), () => { }));
        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => new DocumentProcessingClient(grpc.Object)
            .DownloadAsync("storage-id", destination));
        Assert.Equal(0L, destination.Length);
    }

    private static StoredDocument MetadataFor(byte[] bytes) => new()
    {
        StorageId = "storage-id", FileName = "sample.txt", SizeBytes = bytes.Length, Sha256 = Hash(bytes)
    };

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class FrameReader(IReadOnlyList<DownloadDocumentFrame> frames) : IAsyncStreamReader<DownloadDocumentFrame>
    {
        private int _index = -1;
        public DownloadDocumentFrame Current => frames[_index];
        public Task<bool> MoveNext(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(++_index < frames.Count);
        }
    }
}
