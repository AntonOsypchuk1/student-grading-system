using SGS.DocumentProcessing.Models;
using SGS.DocumentProcessing.Services.Processing;
using SGS.Experiments.Models;

namespace SGS.Experiments.Datasets;

// Derive both smaller evidence profiles from one frozen OCR+diagram run. Never
// rerun OCR or infer blocks from overlapping chunks: only evidence is removed.
public static class EvidenceAblation
{
    public static (PreparedDataset Native, PreparedDataset Ocr) Derive(PreparedDataset full)
    {
        DatasetPreparer.Validate(full.Dataset);
        if (full.ExtractionMode != "ocr" || full.DiagramRecognitionProfile != DiagramGraph.Profile || full.Chunking is null)
        {
            throw new InvalidDataException("A current OCR+diagram snapshot with frozen blocks is required.");
        }

        if (full.Submissions.Count != full.Dataset.Cases.Count ||
            !full.Submissions.Select(s => s.CaseId).ToHashSet().SetEquals(full.Dataset.Cases.Select(c => c.Id)) ||
            full.Submissions.Any(s => s.Blocks is null || string.Join("\n\n", s.Blocks.Select(b => b.Text)) != s.Text))
        {
            throw new InvalidDataException("Prepare again: every case must have its original canonical blocks.");
        }

        if (!full.Submissions.SelectMany(s => s.Sources).Any(s => s.Diagram is not null) ||
            !full.Submissions.SelectMany(s => s.Sources).Any(s => s.ImageId is not null && s.Diagram is null))
        {
            throw new InvalidDataException("No OCR or diagram evidence found: check preparation before running this experiment.");
        }

        foreach (var submission in full.Submissions)
        {
            var sourceIds = submission.Sources.Select(s => s.SourceId).ToHashSet(StringComparer.Ordinal);
            if (sourceIds.Count != submission.Sources.Count || submission.Blocks!.Any(b => !sourceIds.Contains(b.SourceId)))
            {
                throw new InvalidDataException($"Case {submission.CaseId}: invalid canonical block/source relationship.");
            }
        }

        PreparedDataset Profile(bool ocr) => full with
        {
            ExtractionMode = ocr ? "ocr" : "native",
            DiagramRecognitionProfile = ocr ? "disabled" : null,
            OcrPageSegmentationMode = ocr ? full.OcrPageSegmentationMode : null,
            OcrImageScaleFactor = ocr ? full.OcrImageScaleFactor : null,
            OcrConvertToGrayscale = ocr ? full.OcrConvertToGrayscale : null,
            OcrFallbackToSparseText = ocr ? full.OcrFallbackToSparseText : null,
            Submissions = full.Submissions.Select(s => Filter(s, full.Chunking, ocr)).ToArray()
        };
        return (Profile(false), Profile(true));
    }

    private static PreparedCase Filter(PreparedCase submission, ChunkingOptions chunking, bool ocr)
    {
        var sources = submission.Sources.Where(s => s.Diagram is null && (ocr || s.ImageId is null)).ToArray();
        var sourceIds = sources.Select(s => s.SourceId).ToHashSet(StringComparer.Ordinal);
        var blocks = submission.Blocks!.Where(b => sourceIds.Contains(b.SourceId)).ToArray();
        var status = blocks.Length == 0 ? ExtractionStatus.Unreadable : submission.Status;
        string[] warnings = submission.Warnings.Where(w => !w.StartsWith("Diagram recognition failed", StringComparison.Ordinal) &&
                                                           (ocr || !w.StartsWith("OCR failed", StringComparison.Ordinal))).ToArray();
        var document = new ExtractedDocument(submission.Chunks.FirstOrDefault()?.DocumentId ?? submission.SourceSha256,
            SGS.DocumentProcessing.Models.DocumentFormat.Text, sources, blocks, status, warnings);
        return submission with
        {
            Text = string.Join("\n\n", blocks.Select(b => b.Text)), Sources = sources, Blocks = blocks,
            Chunks = new StructureAwareChunker().Chunk(document, chunking), Status = status, Warnings = warnings,
            OcrSummary = ocr ? submission.OcrSummary : null
        };
    }
}
