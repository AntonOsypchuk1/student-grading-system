using System.Text;
using System.Text.Json;
using SGS.Experiments.Serialization;

namespace SGS.Experiments.Reporting;

public static class ExperimentArtifactWriter
{
    public static void EnsureEmptyOutputDirectory(string directory, string errorMessage)
    {
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new IOException(errorMessage);
        }
    }

    public static async Task WriteNewJsonAsync<T>(string file, T value, CancellationToken token,
        bool createDirectory = true)
    {
        if (createDirectory)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        }

        await using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        await JsonSerializer.SerializeAsync(stream, value, BenchmarkJson.Options, token);
    }

    public static StreamWriter CreateJsonLines(string file) =>
        new(new FileStream(file, FileMode.CreateNew, FileAccess.Write));

    public static async Task WriteJsonLineAsync<T>(StreamWriter writer, T value, CancellationToken token)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(value, BenchmarkJson.Lines).AsMemory(), token);
        await writer.FlushAsync(token);
    }

    public static StreamWriter CreateCsv(string file) =>
        new(new FileStream(file, FileMode.CreateNew, FileAccess.Write), new UTF8Encoding(true));

    public static Task WriteCsvRowAsync(StreamWriter writer, IEnumerable<string?> fields, CancellationToken token) =>
        writer.WriteLineAsync(string.Join(",", fields.Select(EscapeCsv)).AsMemory(), token);

    private static string EscapeCsv(string? value)
    {
        value ??= "";
        if (value.Length > 0 && "=+-@\t\r\n".Contains(value.TrimStart(' ').FirstOrDefault()))
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
