using System.Diagnostics;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Tabula;
using Tabula.Extractors;
using UglyToad.PdfPig;

// Offline research probe; never modifies submissions or invokes a model.
if (args is ["--self-test"]) return TableProbeSelfTests.Run();

if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: SGS.TableProbe <manifest.json> <prepared.json> <output.json>");
    return 1;
}

string manifestPath = Path.GetFullPath(args[0]);
string preparedPath = Path.GetFullPath(args[1]);
string outputPath = Path.GetFullPath(args[2]);
if (File.Exists(outputPath))
{
    throw new IOException("Choose a new output path; existing artifacts must not be overwritten.");
}
byte[] manifestBytes = File.ReadAllBytes(manifestPath);
byte[] preparedBytes = File.ReadAllBytes(preparedPath);
using var manifest = JsonDocument.Parse(manifestBytes);
using var prepared = JsonDocument.Parse(preparedBytes);
string manifestHash = Hash(manifestBytes);
if (!string.Equals(manifestHash, prepared.RootElement.GetProperty("manifestSha256").GetString(), StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidDataException("Prepared snapshot belongs to a different manifest.");
}
var expectedHashes = prepared.RootElement.GetProperty("submissions").EnumerateArray().ToDictionary(
    item => item.GetProperty("caseId").GetString()!, item => item.GetProperty("sourceSha256").GetString()!, StringComparer.Ordinal);
var cases = manifest.RootElement.GetProperty("cases").EnumerateArray().ToArray();
if (!expectedHashes.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(cases.Select(item => item.GetProperty("id").GetString()!)) ||
    cases.Length != expectedHashes.Count)
{
    throw new InvalidDataException("Manifest and snapshot case IDs differ.");
}

var results = new List<CaseResult>();
var totalWatch = Stopwatch.StartNew();
foreach (var item in cases)
{
    string id = item.GetProperty("id").GetString()!;
    string relativePath = item.GetProperty("submissionFile").GetString() ?? throw new InvalidDataException("PDF submission required.");
    string path = Path.GetFullPath(relativePath, Path.GetDirectoryName(manifestPath)!);
    if (!Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException($"{id}: this probe accepts PDF submissions only.");
    }
    byte[] bytes = File.ReadAllBytes(path);
    string sourceHash = Hash(bytes);
    if (!string.Equals(sourceHash, expectedHashes[id], StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidDataException($"{id}: source hash differs from the frozen snapshot.");
    }
    var watch = Stopwatch.StartNew();
    var tables = new List<TableResult>();
    var failures = new List<PageFailure>();
    int pageCount = 0;
    try
    {
        using var pdf = PdfDocument.Open(bytes, new ParsingOptions { ClipPaths = true });
        pageCount = pdf.NumberOfPages;
        for (int page = 1; page <= pageCount; page++)
        {
            try
            {
                PageArea area = ObjectExtractor.Extract(pdf, page);
                var candidates = new SpreadsheetExtractionAlgorithm().Extract(area);
                foreach (var table in candidates.OrderByDescending(t => t.Top).ThenBy(t => t.Left))
                {
                    string tableId = $"T{tables.Count + 1}";
                    var rows = table.Rows.Select(row => row.Select(cell => new CellResult(
                        cell.GetText(true), cell.IsSpanning, cell.IsPlaceholder,
                        new Bounds(cell.Left, cell.Bottom, cell.Right, cell.Top))).ToArray()).ToArray();
                    string body = string.Join("\n", rows.Select(row => "|" + string.Join("|", row.Select(cell => EscapeCell(cell.Text))) + "|"));
                    string compact = $"[Table {tableId}]\n{body}";
                    // Same pipe rows, with the earlier XML-like block wrapper, for a fair markup comparison.
                    string xml = $"<block id=\"{tableId}\" type=\"table\" page=\"{page}\">\n{SecurityElement.Escape(body)}\n</block>";
                    tables.Add(new TableResult(tableId, page, new Bounds(table.Left, table.Bottom, table.Right, table.Top),
                        table.RowCount, table.ColumnCount, rows, compact, xml,
                        Encoding.UTF8.GetByteCount(compact), Encoding.UTF8.GetByteCount(xml)));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failures.Add(new PageFailure(page, ex.GetType().Name));
            }
        }
    }
    catch (Exception ex) when (ex is not OutOfMemoryException)
    {
        failures.Add(new PageFailure(null, ex.GetType().Name));
    }
    var normalized = TableCandidateFilter.Filter(tables);
    watch.Stop();
    results.Add(new CaseResult(id, sourceHash, pageCount, watch.Elapsed.TotalMilliseconds,
        normalized.Tables, failures, tables.Count, normalized.Events, tables.Sum(t => (long)t.CompactUtf8Bytes)));
    Console.WriteLine($"{id}: {pageCount} pages, {tables.Count} candidates -> {normalized.Tables.Count} tables, {failures.Count} failures");
}
totalWatch.Stop();
long compactBytes = results.SelectMany(c => c.Tables).Sum(t => (long)t.CompactUtf8Bytes);
long xmlBytes = results.SelectMany(c => c.Tables).Sum(t => (long)t.XmlUtf8Bytes);
var report = new
{
    profile = "tabula-lattice-normalized-v2",
    packageVersion = "1.0.1",
    manifestSha256 = manifestHash,
    preparedSha256 = Hash(preparedBytes),
    coordinateSystem = "PDF points, bottom-left origin; bounds are left,bottom,right,top",
    elapsedMs = totalWatch.Elapsed.TotalMilliseconds,
    documents = results.Count,
    tableCandidates = results.Sum(c => c.RawCandidateCount),
    acceptedTables = results.Sum(c => c.Tables.Count),
    rawCompactUtf8Bytes = results.Sum(c => c.RawCompactUtf8Bytes),
    failures = results.Sum(c => c.Failures.Count),
    compactUtf8Bytes = compactBytes,
    xmlUtf8Bytes = xmlBytes,
    // Byte counts compare table-only serialized payloads, not actual model tokens or the final full prompt.
    cases = results
};
Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write))
{
    JsonSerializer.Serialize(output, report, new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });
}
Console.WriteLine($"{report.tableCandidates} candidates -> {report.acceptedTables} tables; compact: {compactBytes} bytes; XML wrapper: {xmlBytes} bytes. No model calls.");
return report.failures == 0 ? 0 : 2;

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
static string EscapeCell(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal)
    .Replace("|", "\\|", StringComparison.Ordinal).Replace("\r\n", "\n", StringComparison.Ordinal)
    .Replace("\r", "\n", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal);

internal sealed record Bounds(double Left, double Bottom, double Right, double Top);
internal sealed record CellResult(string Text, bool IsSpanning, bool IsPlaceholder, Bounds Bounds);
internal sealed record TableResult(string Id, int Page, Bounds Bounds, int RowCount, int ColumnCount,
    CellResult[][] Rows, string Compact, string Xml, int CompactUtf8Bytes, int XmlUtf8Bytes, string[]? CandidateIds = null);
internal sealed record PageFailure(int? Page, string ExceptionType);
internal sealed record CaseResult(string CaseId, string SourceSha256, int PageCount, double ElapsedMs,
    IReadOnlyList<TableResult> Tables, IReadOnlyList<PageFailure> Failures, int RawCandidateCount,
    IReadOnlyList<FilterEvent> FilterEvents, long RawCompactUtf8Bytes);
