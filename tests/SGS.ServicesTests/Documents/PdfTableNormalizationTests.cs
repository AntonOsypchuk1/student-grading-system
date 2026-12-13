using SGS.DocumentProcessing.Services.Extraction.Tables;

namespace SGS.ServicesTests.Documents;

public sealed class PdfTableNormalizationTests
{
    [Fact]
    public void Filter_removes_enclosing_frame_splits_disjoint_grids_and_deduplicates()
    {
        var frame = new Bounds(0, 0, 100, 100);
        var outer = Cell("whole page", 0, 0, 100, 100);
        var padding = Cell("", 0, 0, 0, 0);
        var enclosingRow = new[] { outer, padding, padding };
        var firstHeader = RowWithArtifact("PK", "FK", 80, 90);
        var firstData = RowWithArtifact("+", "", 70, 80);
        var secondHeader = RowWithArtifact("ID", "Name", 40, 50);
        var secondData = RowWithArtifact("1", "A\rB", 30, 40);

        var result = TableCandidateFilter.Filter([
            Candidate("frame", frame, [[outer]]),
            Candidate("composite", frame, [enclosingRow, firstHeader, firstData, secondHeader, secondData]),
            Candidate("duplicate", frame, [enclosingRow, firstHeader, firstData])]);

        Assert.Equal(2, result.Tables.Count);
        Assert.Equal(2, result.Tables[0].ColumnCount);
        Assert.Equal("", result.Tables[0].Rows[1][1].Text);
        Assert.Equal(2, result.Tables[0].CandidateIds!.Length);
        Assert.Equal("A\nB", result.Tables[1].Rows[1][1].Text);
        Assert.Contains(result.Events, entry => entry.Reason == "no-multirow-grid");
        Assert.Contains(result.Events, entry => entry.Reason == "duplicate-grid");
        Assert.Contains(result.Events, entry => entry.Reason == "enclosing-cell-removed");
        Assert.Contains(result.Events, entry => entry.Reason == "split-disjoint-rows");
    }

    [Fact]
    public void Filter_preserves_meaningful_empty_columns_and_full_width_category_rows()
    {
        var rows = CreateCategoryGrid();
        var bounds = new Bounds(0, 0, 60, 30);

        var result = TableCandidateFilter.Filter([Candidate("merged", bounds, rows)]);

        var table = Assert.Single(result.Tables);
        Assert.Equal(3, table.ColumnCount);
        Assert.Equal("Category", table.Rows[1][0].Text);
        Assert.Equal("", table.Rows[0][1].Text);
        Assert.Equal("", table.Rows[2][1].Text);
    }

    [Fact]
    public void Filter_rejects_nonidentical_overlapping_grids()
    {
        var original = CreateCategoryGrid();
        var changed = CreateCategoryGrid();
        changed[2][2] = changed[2][2] with { Text = "Different" };
        var bounds = new Bounds(0, 0, 60, 30);

        var result = TableCandidateFilter.Filter([
            Candidate("one", bounds, original),
            Candidate("two", bounds, changed)]);

        Assert.Empty(result.Tables);
        Assert.Contains(result.Events, entry => entry.Reason == "ambiguous-overlap");
    }

    [Fact]
    public void Filter_does_not_deduplicate_across_pages()
    {
        var rows = CreateCategoryGrid();
        var bounds = new Bounds(0, 0, 60, 30);
        var first = Candidate("one", bounds, rows);
        var second = Candidate("two", bounds, rows) with { Page = 2 };

        var result = TableCandidateFilter.Filter([first, second]);

        Assert.Equal(2, result.Tables.Count);
    }

    [Fact]
    public void Normalize_does_not_remove_nonempty_narrow_columns()
    {
        var header = RowWithArtifact("PK", "FK", 80, 90);
        header[1] = header[1] with { Text = "!" };
        var data = RowWithArtifact("+", "", 70, 80);

        var normalized = TableNormalizer.Normalize([header, data]);

        Assert.Equal(3, normalized[0].Length);
        Assert.Equal("!", normalized[0][1].Text);
    }

    [Fact]
    public void Serialize_preserves_empty_cells_and_escapes_cell_delimiters()
    {
        CellResult[][] rows =
        [
            [Cell("A|B", 0, 10, 20, 20), Cell("", 20, 10, 40, 20)],
            [Cell("Line 1\nLine 2", 0, 0, 20, 10), Cell("C\\D", 20, 0, 40, 10)]
        ];

        string text = TableTextSerializer.Serialize("1.1", rows);

        Assert.Equal("[Table 1.1]\n|A\\|B||\n|Line 1\\nLine 2|C\\\\D|", text);
    }

    private static CellResult[] RowWithArtifact(string left, string right, double bottom, double top)
    {
        return
        [
            Cell(left, 10, bottom, 40, top),
            Cell("", 40, bottom, 41.8, top),
            Cell(right, 41.8, bottom, 90, top)
        ];
    }

    private static CellResult[][] CreateCategoryGrid()
    {
        var padding = Cell("", 0, 0, 0, 0);
        return
        [
            [Cell("H1", 0, 20, 20, 30), Cell("", 20, 20, 40, 30), Cell("H3", 40, 20, 60, 30)],
            [Cell("Category", 0, 10, 60, 20), padding, padding],
            [Cell("A", 0, 0, 20, 10), Cell("", 20, 0, 40, 10), Cell("C", 40, 0, 60, 10)]
        ];
    }

    private static CellResult Cell(string text, double left, double bottom, double right, double top) =>
        new(text, false, false, new(left, bottom, right, top));

    private static TableResult Candidate(string id, Bounds bounds, CellResult[][] rows) =>
        new(id, 1, bounds, rows.Length, rows[0].Length, rows);
}
