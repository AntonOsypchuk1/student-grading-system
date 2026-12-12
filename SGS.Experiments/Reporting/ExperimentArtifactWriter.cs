using System.Text.Json;
using SGS.Experiments.Serialization;

namespace SGS.Experiments.Reporting;

internal static class ExperimentArtifactWriter
{
    public static async Task WriteNewJsonAsync<T>(string file, T value, CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream, value, BenchmarkJson.Options, token);
    }
}
