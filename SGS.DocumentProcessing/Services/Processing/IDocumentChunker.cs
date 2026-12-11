using SGS.DocumentProcessing.Models;

namespace SGS.DocumentProcessing.Services.Processing;

public interface IDocumentChunker
{
    IReadOnlyList<DocumentChunk> Chunk(ExtractedDocument document,
        ChunkingOptions? options = null);
}
