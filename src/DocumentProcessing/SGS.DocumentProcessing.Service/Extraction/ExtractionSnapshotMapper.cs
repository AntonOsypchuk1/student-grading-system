using Grpc.Core;
using SGS.DocumentProcessing.Service.Storage;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Evidence;
using Core = SGS.DocumentProcessing.Models;
using Wire = SGS.DocumentProcessing.Contracts.Protos;

namespace SGS.DocumentProcessing.Service.Extraction;

internal static class ExtractionSnapshotMapper
{
    public static Wire.ExtractionSnapshot Map(Wire.StoredDocument metadata, string snapshotId,
        string profile, Wire.DocumentExtractionMode mode, Core.DocumentProcessingResult result)
    {
        var document = result.Document;
        var resolver = new EvidenceSourceResolver(document.Sources, document.Blocks);
        if (!resolver.IsValid(result.Chunks))
        {
            throw new RpcException(new Status(StatusCode.DataLoss, "Extraction source spans are invalid."));
        }
        var context = GradingTextInputBuilder.Build(document);
        var snapshot = new Wire.ExtractionSnapshot
        {
            SnapshotId = snapshotId,
            StorageId = metadata.StorageId,
            SourceSha256 = metadata.Sha256,
            ExtractionProfile = profile,
            EvidenceFormat = StructuredEvidenceFormat.Profile,
            Mode = mode,
            Format = document.Format switch
            {
                Core.DocumentFormat.Pdf => Wire.DocumentFormat.Pdf,
                Core.DocumentFormat.Docx => Wire.DocumentFormat.Docx,
                Core.DocumentFormat.Text => Wire.DocumentFormat.Text,
                _ => throw new InvalidDataException("Unknown document format.")
            },
            Status = context.Status switch
            {
                Core.ExtractionStatus.Complete => Wire.DocumentExtractionStatus.Complete,
                Core.ExtractionStatus.Partial => Wire.DocumentExtractionStatus.Partial,
                Core.ExtractionStatus.Unreadable => Wire.DocumentExtractionStatus.Unreadable,
                _ => throw new InvalidDataException("Unknown extraction status.")
            },
            PageCount = context.PageCount,
            DocumentId = document.DocumentId,
            Warnings = { document.Warnings },
            Sources = { document.Sources.Select(MapSource) },
            Blocks = { document.Blocks.Select(MapBlock) },
            Chunks = { result.Chunks.Select(MapChunk) }
        };
        if (context.Failure is not null)
        {
            snapshot.Failure = context.Failure;
        }
        else
        {
            snapshot.CanonicalText = context.Text;
            snapshot.ContextSha256 = DiskDocumentStore.HashText(context.Text);
        }
        return snapshot;
    }

    private static Wire.DocumentSource MapSource(Core.DocumentSource source)
    {
        var mapped = new Wire.DocumentSource
        {
            SourceId = source.SourceId,
            Text = source.Text,
            Status = source.Status switch
            {
                Core.SourceExtractionStatus.Extracted => Wire.DocumentSourceStatus.Extracted,
                Core.SourceExtractionStatus.EmptyOrUnreadable => Wire.DocumentSourceStatus.EmptyOrUnreadable,
                _ => throw new InvalidDataException("Unknown source status.")
            },
            HasNonTextContent = source.HasNonTextContent
        };
        if (source.PageNumber is int page) mapped.PageNumber = page;
        if (source.ImageId is not null) mapped.ImageId = source.ImageId;
        if (source.TableRegion is { } region)
        {
            mapped.TableRegion = new Wire.TableProvenance
            {
                ParentSourceId = region.ParentSourceId, NativeStartOffset = region.NativeStartOffset,
                NativeLength = region.NativeLength, Left = region.Left, Bottom = region.Bottom,
                Right = region.Right, Top = region.Top, RowCount = region.RowCount, ColumnCount = region.ColumnCount
            };
        }
        if (source.VisualEvidence is { } visual)
        {
            mapped.VisualEvidence = MapVisual(visual);
        }
        return mapped;
    }

    private static Wire.VisualProvenance MapVisual(Core.VisualEvidenceInfo visual)
    {
        var mapped = new Wire.VisualProvenance
        {
            Sha256 = visual.Sha256, ParentSourceId = visual.ParentSourceId,
            Profile = visual.Profile, Status = visual.Status
        };
        if (visual.Bounds is { } bounds)
        {
            mapped.Bounds = new Wire.ImageBounds
            {
                X = bounds.X, Y = bounds.Y, Width = bounds.Width, Height = bounds.Height
            };
        }
        if (visual.OriginalSha256 is not null) mapped.OriginalSha256 = visual.OriginalSha256;
        if (visual.Model is not null) mapped.Model = visual.Model;
        if (visual.Provider is not null) mapped.Provider = visual.Provider;
        if (visual.GenerationId is not null) mapped.GenerationId = visual.GenerationId;
        if (visual.Failure is not null) mapped.Failure = visual.Failure;
        return mapped;
    }

    private static Wire.DocumentBlock MapBlock(Core.DocumentBlock block)
    {
        var mapped = new Wire.DocumentBlock
        {
            BlockId = block.BlockId, Text = block.Text, SourceId = block.SourceId, StartOffset = block.StartOffset,
            Kind = block.Kind switch
            {
                Core.DocumentContentKind.Heading => Wire.DocumentBlockKind.Heading,
                Core.DocumentContentKind.Paragraph => Wire.DocumentBlockKind.Paragraph,
                Core.DocumentContentKind.Table => Wire.DocumentBlockKind.Table,
                Core.DocumentContentKind.OcrText => Wire.DocumentBlockKind.OcrText,
                Core.DocumentContentKind.Diagram => Wire.DocumentBlockKind.Diagram,
                Core.DocumentContentKind.VisualEvidence => Wire.DocumentBlockKind.VisualEvidence,
                _ => throw new InvalidDataException("Unknown document block kind.")
            }
        };
        if (block.SectionPath is not null) mapped.SectionPath = block.SectionPath;
        return mapped;
    }

    private static Wire.DocumentChunk MapChunk(Core.DocumentChunk chunk)
    {
        var mapped = new Wire.DocumentChunk
        {
            ChunkId = chunk.ChunkId, Text = chunk.Text, EstimatedTokens = chunk.EstimatedTokens,
            Sources = { chunk.Sources.Select(MapSpan) }
        };
        if (chunk.SectionPath is not null) mapped.SectionPath = chunk.SectionPath;
        return mapped;
    }

    private static Wire.SourceSpan MapSpan(Core.ChunkSourceSpan span)
    {
        var mapped = new Wire.SourceSpan
        {
            BlockId = span.BlockId, SourceId = span.SourceId,
            StartOffset = span.StartOffset, Length = span.Length
        };
        if (span.PageNumber is int page) mapped.PageNumber = page;
        return mapped;
    }
}
