using System.Text;
using System.Text.Json;
using SGS.Experiments.Reporting;
using SGS.Experiments.Serialization;

namespace SGS.ServicesTests.Documents;

public sealed class ExperimentArtifactWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"sgs-artifacts-{Guid.NewGuid():N}");

    public ExperimentArtifactWriterTests()
    {
        Directory.CreateDirectory(_directory);
    }

    [Fact]
    public void Output_directory_guard_accepts_missing_directory_without_creating_it()
    {
        string output = Path.Combine(_directory, "missing");

        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(output, "Output directory must be empty.");

        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void Output_directory_guard_accepts_empty_directory()
    {
        ExperimentArtifactWriter.EnsureEmptyOutputDirectory(_directory, "Output directory must be empty.");

        Assert.Empty(Directory.EnumerateFileSystemEntries(_directory));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Output_directory_guard_rejects_existing_entries_without_changing_them(bool subdirectory)
    {
        const string message = "Existing experiment results must be preserved.";
        string entry = Path.Combine(_directory, "existing");
        if (subdirectory)
        {
            Directory.CreateDirectory(entry);
        }
        else
        {
            File.WriteAllText(entry, "original result");
        }

        var exception = Assert.Throws<IOException>(() =>
            ExperimentArtifactWriter.EnsureEmptyOutputDirectory(_directory, message));

        Assert.Equal(message, exception.Message);
        Assert.Equal(entry, Assert.Single(Directory.EnumerateFileSystemEntries(_directory)));
        if (subdirectory)
        {
            Assert.True(Directory.Exists(entry));
        }
        else
        {
            Assert.Equal("original result", File.ReadAllText(entry));
        }
    }

    [Fact]
    public async Task Json_preserves_benchmark_serialization_and_creates_parent_directory()
    {
        string path = Path.Combine(_directory, "nested", "result.json");
        var value = new { CaseId = "lab-1", Explanation = "Доказ", Score = 2.5, Missing = (string?)null };

        await ExperimentArtifactWriter.WriteNewJsonAsync(path, value, CancellationToken.None);

        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(value, BenchmarkJson.Options),
            await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Json_does_not_create_parent_when_disabled()
    {
        string parent = Path.Combine(_directory, "missing");
        string path = Path.Combine(parent, "result.json");

        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => ExperimentArtifactWriter.WriteNewJsonAsync(
            path, new { Score = 1 }, CancellationToken.None, createDirectory: false));
        Assert.False(Directory.Exists(parent));
    }

    [Theory]
    [InlineData("json")]
    [InlineData("jsonl")]
    [InlineData("csv")]
    public async Task Existing_artifacts_are_never_overwritten(string format)
    {
        string path = Path.Combine(_directory, $"result.{format}");
        byte[] original = Encoding.UTF8.GetBytes("existing result");
        await File.WriteAllBytesAsync(path, original);

        if (format == "json")
        {
            await Assert.ThrowsAsync<IOException>(() => ExperimentArtifactWriter.WriteNewJsonAsync(
                path, new { Score = 1 }, CancellationToken.None));
        }
        else if (format == "jsonl")
        {
            Assert.Throws<IOException>(() => { using var writer = ExperimentArtifactWriter.CreateJsonLines(path); });
        }
        else
        {
            Assert.Throws<IOException>(() => { using var writer = ExperimentArtifactWriter.CreateCsv(path); });
        }

        Assert.Equal(original, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task Json_lines_are_flushed_immediately_with_no_bom()
    {
        string path = Path.Combine(_directory, "results.jsonl");
        var first = new { CaseId = "lab-1", Score = 2.5, Explanation = "рядок\nдва" };
        var second = new { CaseId = "lab-2", Score = 4.0 };
        string expectedFirst = JsonSerializer.Serialize(first, BenchmarkJson.Lines) + Environment.NewLine;
        string expectedSecond = JsonSerializer.Serialize(second, BenchmarkJson.Lines) + Environment.NewLine;

        await using var writer = ExperimentArtifactWriter.CreateJsonLines(path);
        await ExperimentArtifactWriter.WriteJsonLineAsync(writer, first, CancellationToken.None);
        Assert.Equal(Encoding.UTF8.GetBytes(expectedFirst), await ReadOpenFileAsync(path));

        await ExperimentArtifactWriter.WriteJsonLineAsync(writer, second, CancellationToken.None);
        Assert.Equal(Encoding.UTF8.GetBytes(expectedFirst + expectedSecond), await ReadOpenFileAsync(path));
    }

    [Fact]
    public async Task Csv_preserves_bom_quoting_and_spreadsheet_formula_protection()
    {
        string path = Path.Combine(_directory, "review.csv");
        await using (var writer = ExperimentArtifactWriter.CreateCsv(path))
        {
            await writer.WriteLineAsync("header1,header2".AsMemory(), CancellationToken.None);
            string?[] fields = [null, "", "a,b", "a\"b", "line\nbreak", " =1+1", "+1", "-1", "@x", "\tx", "\rx", "\nx", "доказ"];
            await ExperimentArtifactWriter.WriteCsvRowAsync(writer, fields, CancellationToken.None);
        }

        string expected = "header1,header2" + Environment.NewLine +
            "\"\",\"\",\"a,b\",\"a\"\"b\",\"line\nbreak\",\"' =1+1\",\"'+1\",\"'-1\",\"'@x\",\"'\tx\",\"'\rx\",\"'\nx\",\"доказ\"" + Environment.NewLine;
        byte[] bytes = [.. new UTF8Encoding(true).GetPreamble(), .. Encoding.UTF8.GetBytes(expected)];
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    private static async Task<byte[]> ReadOpenFileAsync(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }
}
