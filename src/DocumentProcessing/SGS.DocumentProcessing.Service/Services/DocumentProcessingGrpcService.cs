using Google.Protobuf;
using Grpc.Core;
using SGS.DocumentProcessing.Contracts;
using SGS.DocumentProcessing.Contracts.Protos;
using SGS.DocumentProcessing.Interfaces;
using SGS.DocumentProcessing.Service.Extraction;
using SGS.DocumentProcessing.Service.Storage;
using SGS.DocumentProcessing.Services.Processing;

namespace SGS.DocumentProcessing.Service.Services;

public sealed class DocumentProcessingGrpcService(DiskDocumentStore store, IDocumentProcessor processor,
    IDocumentTextExtractionManager textExtraction, IDocumentChunker chunker, ExtractionProfile profile,
    ILogger<DocumentProcessingGrpcService> logger)
    : DocumentProcessingRpc.DocumentProcessingRpcBase
{
    public override Task<StoredDocument> Upload(IAsyncStreamReader<UploadDocumentFrame> requestStream,
        ServerCallContext context) => RunAsync(token => store.UploadAsync(requestStream, token), context);

    public override Task Download(DownloadDocumentRequest request, IServerStreamWriter<DownloadDocumentFrame> responseStream,
        ServerCallContext context) => RunAsync(async token =>
        {
            var metadata = await store.ReadMetadataAsync(request.StorageId, token);
            await using var source = await store.OpenVerifiedAsync(metadata, token);
            await responseStream.WriteAsync(new DownloadDocumentFrame { Document = metadata });
            byte[] buffer = new byte[DocumentTransferLimits.MaxChunkBytes];
            while (true)
            {
                int read = await source.ReadAsync(buffer.AsMemory(), token);
                if (read == 0)
                {
                    break;
                }
                token.ThrowIfCancellationRequested();
                await responseStream.WriteAsync(new DownloadDocumentFrame { Data = ByteString.CopyFrom(buffer, 0, read) });
            }
            return true;
        }, context);

    public override Task<DeleteDocumentResponse> Delete(DeleteDocumentRequest request, ServerCallContext context) =>
        RunAsync(token => Task.FromResult(new DeleteDocumentResponse { Deleted = store.Delete(request.StorageId, token) }), context);

    public override Task<ExtractionSnapshot> Extract(ExtractDocumentRequest request, ServerCallContext context) =>
        RunAsync(async token =>
        {
            if (request.Mode is not (DocumentExtractionMode.Native or DocumentExtractionMode.Ocr))
            {
                throw Error(StatusCode.InvalidArgument, "Select Native or OCR extraction mode.");
            }
            var metadata = await store.ReadMetadataAsync(request.StorageId, token);
            if (!string.Equals(Path.GetExtension(metadata.FileName), ".pdf", StringComparison.OrdinalIgnoreCase))
            {
                throw Error(StatusCode.InvalidArgument, "Structured grading extraction is supported for PDF only.");
            }
            string snapshotId = DiskDocumentStore.HashText($"{metadata.StorageId}:{metadata.Sha256}:{profile.Id}:{request.Mode}");
            await using var source = await store.OpenVerifiedAsync(metadata, token);
            var existing = await store.FindSnapshotAsync(metadata, snapshotId, token);
            if (existing is not null)
            {
                if (existing.Mode != request.Mode || existing.ExtractionProfile != profile.Id)
                {
                    throw Error(StatusCode.DataLoss, "Stored extraction profile does not match the request.");
                }
                return existing;
            }
            byte[] bytes = new byte[(int)metadata.SizeBytes];
            await source.ReadExactlyAsync(bytes.AsMemory(), token);
            var result = request.Mode == DocumentExtractionMode.Native
                ? await processor.ProcessAsync(metadata.FileName, bytes, profile.Chunking, token)
                : await processor.ProcessWithOcrAsync(metadata.FileName, bytes, profile.Chunking, token);
            if (request.Mode == DocumentExtractionMode.Ocr)
            {
                if (profile.LiveVision is { } liveVision)
                {
                    result = await liveVision.EnrichAsync(bytes, result, chunker, profile.Chunking, token);
                }
                else if (profile.VisualEvidence is { } visualEvidence)
                {
                    result = await visualEvidence.EnrichAsync(bytes, result, chunker, profile.Chunking, token);
                }
            }
            var snapshot = ExtractionSnapshotMapper.Map(metadata, snapshotId, profile.Id, request.Mode, result);
            await store.SaveSnapshotAsync(snapshot, result, token);
            return snapshot;
        }, context);

    public override Task<ExtractionSnapshot> GetExtraction(GetExtractionRequest request, ServerCallContext context) =>
        RunAsync(async token =>
        {
            var metadata = await store.ReadMetadataAsync(request.StorageId, token);
            return await store.FindSnapshotAsync(metadata, request.SnapshotId, token)
                ?? throw Error(StatusCode.NotFound, "Extraction snapshot not found.");
        }, context);

    public override Task<ExtractLegacyTextResponse> ExtractLegacyText(ExtractLegacyTextRequest request,
        ServerCallContext context) => RunAsync(async token =>
        {
            var metadata = await store.ReadMetadataAsync(request.StorageId, token);
            await using var source = await store.OpenVerifiedAsync(metadata, token);
            byte[] bytes = new byte[(int)metadata.SizeBytes];
            await source.ReadExactlyAsync(bytes.AsMemory(), token);
            // Do not substitute the structured context: the existing grading input is flat text.
            string text = await textExtraction.ExtractTextAsync(metadata.FileName, bytes, token);
            var response = new ExtractLegacyTextResponse
            {
                StorageId = metadata.StorageId, SourceSha256 = metadata.Sha256,
                Text = text, TextSha256 = DiskDocumentStore.HashText(text)
            };
            if (response.CalculateSize() > DocumentTransferLimits.MaxSnapshotMessageBytes)
            {
                throw Error(StatusCode.ResourceExhausted, "Legacy text exceeds the message limit.");
            }
            return response;
        }, context);

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, ServerCallContext context)
    {
        // Bound the single-operation lease even for raw generated clients. The
        // typed client supplies a default deadline; a small tolerance permits gRPC rounding.
        if (context.Deadline == DateTime.MaxValue || context.Deadline > DateTime.UtcNow.AddMinutes(5).AddSeconds(5))
        {
            throw Error(StatusCode.InvalidArgument, "A deadline of at most five minutes is required.");
        }
        var token = context.CancellationToken;
        try
        {
            using var lease = store.Enter(token);
            return await operation(token);
        }
        catch (RpcException)
        {
            throw;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw Error(StatusCode.Cancelled, "Document operation cancelled.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Avoid returning filesystem paths, student content or parser details.
            logger.LogError("Document operation failed ({ExceptionType}).", ex.GetType().Name);
            throw Error(StatusCode.Internal, "Document operation failed.");
        }
    }

    private static RpcException Error(StatusCode code, string detail) => new(new Status(code, detail));
}
