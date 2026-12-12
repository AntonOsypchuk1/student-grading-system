using SGS.Experiments.Reporting;
using SGS.Experiments.Retrieval;

namespace SGS.Experiments.Commands;

internal static class RetrieveEvidenceCommand
{
    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        string preparedPath = args[1];
        string annotationPath = args[2];
        string retrievalOutput = args[3];
        string topKText = args[4];
        string? embeddingPath = args.Length == 6 ? args[5] : null;
        if (!int.TryParse(topKText, out int topK) || topK is < 1 or > 100)
        {
            throw new ArgumentException("Retrieval topK must be between 1 and 100.");
        }
        var report = await RetrievalBenchmark.RunAsync(preparedPath, annotationPath, topK, cancellationToken, embeddingPath);
        await ExperimentArtifactWriter.WriteNewJsonAsync(retrievalOutput, report, cancellationToken);
        Console.WriteLine($"Recorded {report.Rows.Count} criterion/retriever rows. No grading calls or embedding inference.");
        return 0;
    }
}
