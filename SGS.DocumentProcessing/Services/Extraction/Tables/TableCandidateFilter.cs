namespace SGS.DocumentProcessing.Services.Extraction.Tables;

internal sealed record FilterEvent(string CandidateId, string Reason);
internal sealed record FilterResult(IReadOnlyList<TableResult> Tables, IReadOnlyList<FilterEvent> Events);

internal static class TableCandidateFilter
{
    private const double GeometryTolerance = 0.5;
    private const double RowGapTolerance = 2.5;

    private sealed record Region(int Page, Bounds Bounds, CellResult[][] Rows, List<string> CandidateIds);

    public static FilterResult Filter(IReadOnlyList<TableResult> candidates)
    {
        var regions = new List<Region>();
        var events = new List<FilterEvent>();
        foreach (var candidate in candidates)
        {
            var rows = candidate.Rows.ToList();
            if (rows.Count == 0 || rows.Any(r => r.Length != candidate.ColumnCount) ||
                rows.SelectMany(r => r).Any(c => !TableNormalizer.HasBounds(c.Bounds) && !TableNormalizer.IsPadding(c)
                    && !c.IsPlaceholder))
            {
                events.Add(new(candidate.Id, "invalid-cell-geometry"));
                continue;
            }

            // An outer cell covering all inner rows is not a normal colspan.
            // Keep actual full-width category rows (which do not enclose other rows).
            var realCells = rows.SelectMany(r => r).Where(c => TableNormalizer.HasBounds(c.Bounds)).ToArray();
            var enclosing = rows.Where(row => row.Count(c => TableNormalizer.HasBounds(c.Bounds)) == 1 &&
                row.Where(c => !TableNormalizer.HasBounds(c.Bounds)).All(TableNormalizer.IsPadding) &&
                row.Any(c => TableNormalizer.HasBounds(c.Bounds) && SameBounds(c.Bounds, candidate.Bounds) &&
                    realCells.Count(other => !ReferenceEquals(c, other) && StrictlyContains(c.Bounds, other.Bounds)) >= 2 &&
                    realCells.All(other => ReferenceEquals(c, other) || StrictlyContains(c.Bounds, other.Bounds)))).ToArray();
            foreach (var row in enclosing)
            {
                rows.Remove(row);
                events.Add(new(candidate.Id, "enclosing-cell-removed"));
            }

            // Split disjoint vertical row groups; preserve continuous grids and merged rows.
            var groups = new List<List<CellResult[]>>();
            double previousBottom = double.NaN;
            bool invalid = false;
            foreach (var row in rows)
            {
                var cells = row.Where(c => TableNormalizer.HasBounds(c.Bounds)).ToArray();
                if (cells.Length == 0) { invalid = true; break; }
                var bounds = Union(cells.Select(c => c.Bounds));
                if (groups.Count == 0 || previousBottom - bounds.Top > RowGapTolerance)
                {
                    groups.Add(new());
                }

                groups[^1].Add(row);
                previousBottom = bounds.Bottom;
            }
            if (invalid)
            {
                events.Add(new(candidate.Id, "row-without-geometry"));
                continue;
            }
            if (groups.Count > 1)
            {
                events.Add(new(candidate.Id, "split-disjoint-rows"));
            }

            foreach (var group in groups)
            {
                // A single-cell frame is not a supported multi-row, multi-column table.
                if (group.Count < 2 || group.Count(r => r.Count(c => TableNormalizer.HasBounds(c.Bounds)) >= 2) < 2)
                {
                    events.Add(new(candidate.Id, "no-multirow-grid"));
                    continue;
                }
                var normalized = TableNormalizer.Normalize(group.ToArray());
                if (normalized[0].Length < 2 || !normalized.SelectMany(r => r).Any(c => !string.IsNullOrWhiteSpace(c.Text)))
                {
                    events.Add(new(candidate.Id, "empty-or-single-column-grid"));
                    continue;
                }
                var bounds = Union(normalized.SelectMany(r => r).Where(c => TableNormalizer.HasBounds(c.Bounds)).Select(c => c.Bounds));
                var duplicate = regions.FirstOrDefault(r => r.Page == candidate.Page && SameBounds(r.Bounds, bounds) &&
                    SameGrid(r.Rows, normalized));
                if (duplicate is not null)
                {
                    if (!duplicate.CandidateIds.Contains(candidate.Id))
                    {
                        duplicate.CandidateIds.Add(candidate.Id);
                    }

                    events.Add(new(candidate.Id, "duplicate-grid"));
                    continue;
                }
                regions.Add(new(candidate.Page, bounds, normalized, [candidate.Id]));
            }
        }

        // Nonidentical overlapping grids are ambiguous. Do not silently pick one;
        // downstream native text must remain available for unresolved regions.
        var conflicts = new HashSet<Region>();
        for (int i = 0; i < regions.Count; i++)
        for (int j = i + 1; j < regions.Count; j++)
        {
            var a = regions[i]; var b = regions[j];
            if (a.Page != b.Page || !Overlaps(a.Bounds, b.Bounds))
            {
                continue;
            }

            conflicts.Add(a); conflicts.Add(b);
        }
        foreach (var region in conflicts)
            foreach (string id in region.CandidateIds)
        {
            events.Add(new(id, "ambiguous-overlap"));
        }

        var tables = regions.Where(r => !conflicts.Contains(r)).OrderBy(r => r.Page)
            .ThenByDescending(r => r.Bounds.Top).ThenBy(r => r.Bounds.Left)
            .Select((r, i) => TableNormalizer.Render($"T{i + 1}", r.Page, r.Bounds, r.Rows, r.CandidateIds.ToArray()))
            .ToArray();
        return new(tables, events);
    }

    private static bool SameGrid(CellResult[][] a, CellResult[][] b) => a.Length == b.Length &&
        a.Zip(b).All(pair => pair.First.Length == pair.Second.Length && pair.First.Zip(pair.Second).All(c =>
            c.First.Text == c.Second.Text && c.First.IsSpanning == c.Second.IsSpanning &&
            c.First.IsPlaceholder == c.Second.IsPlaceholder && SameBounds(c.First.Bounds, c.Second.Bounds)));
    private static bool SameBounds(Bounds a, Bounds b) => Math.Abs(a.Left - b.Left) <= GeometryTolerance &&
        Math.Abs(a.Right - b.Right) <= GeometryTolerance && Math.Abs(a.Bottom - b.Bottom) <= GeometryTolerance &&
        Math.Abs(a.Top - b.Top) <= GeometryTolerance;
    private static bool StrictlyContains(Bounds a, Bounds b) => !SameBounds(a, b) &&
        a.Left <= b.Left + GeometryTolerance && a.Right >= b.Right - GeometryTolerance &&
        a.Bottom <= b.Bottom + GeometryTolerance && a.Top >= b.Top - GeometryTolerance;
    private static bool Overlaps(Bounds a, Bounds b) => Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > GeometryTolerance &&
        Math.Min(a.Top, b.Top) - Math.Max(a.Bottom, b.Bottom) > GeometryTolerance;
    private static Bounds Union(IEnumerable<Bounds> bounds)
    {
        var all = bounds.ToArray();
        return new(all.Min(b => b.Left), all.Min(b => b.Bottom), all.Max(b => b.Right), all.Max(b => b.Top));
    }
}
