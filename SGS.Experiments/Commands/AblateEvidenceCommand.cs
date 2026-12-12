using System.Text.Json;
using SGS.Experiments.Reporting;
using SGS.Experiments.Configuration;
using SGS.Experiments.Datasets;
using SGS.Experiments.Models;
using SGS.Experiments.Serialization;

namespace SGS.Experiments.Commands;

internal static class AblateEvidenceCommand
{
    public static async Task<int> RunAsync(ExperimentSettings settings, CancellationToken cancellationToken)
    {
        byte[] bytes = await File.ReadAllBytesAsync(settings.PreparedPath, cancellationToken);
        var full = JsonSerializer.Deserialize<PreparedDataset>(bytes, BenchmarkJson.Options)
            ?? throw new InvalidDataException("Prepared dataset is empty.");
        var (native, ocr) = EvidenceAblation.Derive(full);
        string output = settings.OutputDirectory;
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        {
            throw new IOException("Ablation output directory must be empty.");
        }

        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "native.json"), native, cancellationToken);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "ocr.json"), ocr, cancellationToken);
        await ExperimentArtifactWriter.WriteNewJsonAsync(Path.Combine(output, "ablation.json"), new
        {
            full.ManifestSha256, fullPreparedSha256 = DatasetPreparer.Sha256(bytes),
            nativePreparedSha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(Path.Combine(output, "native.json"), cancellationToken)),
            ocrPreparedSha256 = DatasetPreparer.Sha256(await File.ReadAllBytesAsync(Path.Combine(output, "ocr.json"), cancellationToken))
        }, cancellationToken);
        Console.WriteLine("Derived native and OCR-only snapshots from the exact full snapshot. No model calls.");
        return 0;
    }
}
