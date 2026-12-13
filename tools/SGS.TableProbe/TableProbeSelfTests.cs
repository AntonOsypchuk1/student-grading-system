// Dependency-free regression checks for the isolated probe; run with --self-test.
internal static class TableProbeSelfTests
{
    public static int Run()
    {
        var frame = new Bounds(0, 0, 100, 100);
        var outer = Cell("whole page", 0, 0, 100, 100);
        var blank = Cell("", 0, 0, 0, 0);
        var a = new[] { Cell("PK", 10, 80, 40, 90), Cell("", 40, 80, 41.8, 90), Cell("FK", 41.8, 80, 90, 90) };
        var b = new[] { Cell("+", 10, 70, 40, 80), Cell("", 40, 70, 41.8, 80), Cell("", 41.8, 70, 90, 80) };
        var c = new[] { Cell("ID", 10, 40, 40, 50), Cell("", 40, 40, 41.8, 50), Cell("Name", 41.8, 40, 90, 50) };
        var d = new[] { Cell("1", 10, 30, 40, 40), Cell("", 40, 30, 41.8, 40), Cell("A\rB", 41.8, 30, 90, 40) };
        var prefix = new[] { outer, blank, blank };
        var result = TableCandidateFilter.Filter([
            Raw("frame", frame, [[outer]]),
            Raw("composite", frame, [prefix, a, b, c, d]),
            Raw("duplicate", frame, [prefix, a, b])]);
        Check(result.Tables.Count == 2, "Enclosing frame, split and deduplication");
        Check(result.Tables[0].ColumnCount == 2 && result.Tables[0].Rows[1][1].Text == "", "Remove only narrow empty column; retain actual empty cell");
        Check(result.Tables[0].CandidateIds!.Length == 2, "Duplicate provenance");
        Check(result.Tables[1].Rows[1][1].Text == "A\nB", "Multiline cell preserved");
        Check(result.Events.Any(e => e.Reason == "no-multirow-grid") && result.Events.Any(e => e.Reason == "duplicate-grid"), "Filter audit");

        var h = new[] { Cell("H1", 0, 20, 20, 30), Cell("", 20, 20, 40, 30), Cell("H3", 40, 20, 60, 30) };
        var category = new[] { Cell("Category", 0, 10, 60, 20), blank, blank };
        var data = new[] { Cell("A", 0, 0, 20, 10), Cell("", 20, 0, 40, 10), Cell("C", 40, 0, 60, 10) };
        var region = new Bounds(0, 0, 60, 30);
        var merged = TableCandidateFilter.Filter([Raw("merged", region, [h, category, data])]);
        Check(merged.Tables.Count == 1 && merged.Tables[0].ColumnCount == 3 && merged.Tables[0].Rows[1][0].Text == "Category", "Wide empty column and full-width category row retained");
        var changed = data.ToArray();
        changed[2] = changed[2] with { Text = "Different" };
        var conflict = TableCandidateFilter.Filter([Raw("one", region, [h, category, data]), Raw("two", region, [h, category, changed])]);
        Check(conflict.Tables.Count == 0 && conflict.Events.Any(e => e.Reason == "ambiguous-overlap"), "Reject conflicting overlapping grids");
        var otherPage = Raw("two", region, [h, category, data]) with { Page = 2 };
        Check(TableCandidateFilter.Filter([Raw("one", region, [h, category, data]), otherPage]).Tables.Count == 2, "Never deduplicate across pages");
        var narrowText = a.ToArray();
        narrowText[1] = narrowText[1] with { Text = "!" };
        Check(TableNormalizer.Normalize([narrowText, b])[0].Length == 3, "Never remove a nonempty narrow column");
        Console.WriteLine("Table probe self-tests passed. No model calls.");
        return 0;
    }

    private static CellResult Cell(string text, double left, double bottom, double right, double top) =>
        new(text, false, false, new(left, bottom, right, top));
    private static TableResult Raw(string id, Bounds bounds, CellResult[][] rows) =>
        new(id, 1, bounds, rows.Length, rows[0].Length, rows, "", "", 0, 0);
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException($"Table probe regression failed: {name}");
    }
}
