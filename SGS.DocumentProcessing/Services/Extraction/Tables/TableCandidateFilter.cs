namespace SGS.DocumentProcessing.Services.Extraction.Tables;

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
            AddCandidateRegions(candidate, regions, events);
        }

        var conflicts = FindConflicts(regions);
        foreach (var region in conflicts)
        {
            foreach (string id in region.CandidateIds)
            {
                events.Add(new(id, "ambiguous-overlap"));
            }
        }

        var tables = regions.Where(region => !conflicts.Contains(region))
            .OrderBy(region => region.Page)
            .ThenByDescending(region => region.Bounds.Top)
            .ThenBy(region => region.Bounds.Left)
            .Select((region, index) => new TableResult($"T{index + 1}", region.Page, region.Bounds,
                region.Rows.Length, region.Rows[0].Length, region.Rows, region.CandidateIds.ToArray()))
            .ToArray();

        return new FilterResult(tables, events);
    }

    private static void AddCandidateRegions(TableResult candidate, List<Region> regions, List<FilterEvent> events)
    {
        var rows = candidate.Rows.ToList();
        if (!HasValidGrid(candidate))
        {
            events.Add(new(candidate.Id, "invalid-cell-geometry"));
            return;
        }

        RemoveEnclosingRows(candidate, rows, events);
        var groups = SplitRowGroups(rows);
        if (groups is null)
        {
            events.Add(new(candidate.Id, "row-without-geometry"));
            return;
        }

        if (groups.Count > 1)
        {
            events.Add(new(candidate.Id, "split-disjoint-rows"));
        }

        foreach (var group in groups)
        {
            AddNormalizedRegion(candidate, group, regions, events);
        }
    }

    private static bool HasValidGrid(TableResult candidate)
    {
        return candidate.Rows.Length > 0 &&
            candidate.Rows.All(row => row.Length == candidate.ColumnCount) &&
            candidate.Rows.SelectMany(row => row).All(cell =>
                cell.Bounds.HasGeometry || cell.IsPadding || cell.IsPlaceholder);
    }

    private static void RemoveEnclosingRows(TableResult candidate, List<CellResult[]> rows, List<FilterEvent> events)
    {
        var realCells = rows.SelectMany(row => row).Where(cell => cell.Bounds.HasGeometry).ToArray();
        var enclosingRows = rows.Where(row => IsEnclosingRow(row, candidate.Bounds, realCells)).ToArray();
        foreach (var row in enclosingRows)
        {
            rows.Remove(row);
            events.Add(new(candidate.Id, "enclosing-cell-removed"));
        }
    }

    private static bool IsEnclosingRow(CellResult[] row, Bounds candidateBounds, CellResult[] realCells)
    {
        // A decorative outer cell encloses other rows; a normal category row does not.
        var cells = row.Where(cell => cell.Bounds.HasGeometry).ToArray();
        if (cells.Length != 1 || row.Any(cell => !cell.Bounds.HasGeometry && !cell.IsPadding))
        {
            return false;
        }

        var outer = cells[0];
        if (!SameBounds(outer.Bounds, candidateBounds))
        {
            return false;
        }

        var innerCells = realCells.Where(cell => !ReferenceEquals(cell, outer)).ToArray();
        return innerCells.Length >= 2 && innerCells.All(cell => StrictlyContains(outer.Bounds, cell.Bounds));
    }

    private static List<List<CellResult[]>>? SplitRowGroups(IReadOnlyList<CellResult[]> rows)
    {
        var groups = new List<List<CellResult[]>>();
        double previousBottom = double.NaN;
        foreach (var row in rows)
        {
            var cells = row.Where(cell => cell.Bounds.HasGeometry).ToArray();
            if (cells.Length == 0)
            {
                return null;
            }

            var bounds = Union(cells.Select(cell => cell.Bounds));
            if (groups.Count == 0 || previousBottom - bounds.Top > RowGapTolerance)
            {
                groups.Add([]);
            }

            groups[^1].Add(row);
            previousBottom = bounds.Bottom;
        }

        return groups;
    }

    private static void AddNormalizedRegion(TableResult candidate, List<CellResult[]> group,
        List<Region> regions, List<FilterEvent> events)
    {
        // A single-cell frame is not a supported multi-row, multi-column table.
        if (group.Count < 2 || group.Count(row => row.Count(cell => cell.Bounds.HasGeometry) >= 2) < 2)
        {
            events.Add(new(candidate.Id, "no-multirow-grid"));
            return;
        }

        var normalized = TableNormalizer.Normalize(group.ToArray());
        if (normalized[0].Length < 2 ||
            !normalized.SelectMany(row => row).Any(cell => !string.IsNullOrWhiteSpace(cell.Text)))
        {
            events.Add(new(candidate.Id, "empty-or-single-column-grid"));
            return;
        }

        var bounds = Union(normalized.SelectMany(row => row)
            .Where(cell => cell.Bounds.HasGeometry).Select(cell => cell.Bounds));
        var duplicate = regions.FirstOrDefault(region => region.Page == candidate.Page &&
            SameBounds(region.Bounds, bounds) && SameGrid(region.Rows, normalized));

        if (duplicate is null)
        {
            regions.Add(new(candidate.Page, bounds, normalized, [candidate.Id]));
            return;
        }

        if (!duplicate.CandidateIds.Contains(candidate.Id))
        {
            duplicate.CandidateIds.Add(candidate.Id);
        }

        events.Add(new(candidate.Id, "duplicate-grid"));
    }

    private static HashSet<Region> FindConflicts(IReadOnlyList<Region> regions)
    {
        // Conflicting grids are ambiguous; leave their native text untouched.
        var conflicts = new HashSet<Region>();
        for (int i = 0; i < regions.Count; i++)
        {
            for (int j = i + 1; j < regions.Count; j++)
            {
                var first = regions[i];
                var second = regions[j];
                if (first.Page == second.Page && Overlaps(first.Bounds, second.Bounds))
                {
                    conflicts.Add(first);
                    conflicts.Add(second);
                }
            }
        }

        return conflicts;
    }

    private static bool SameGrid(CellResult[][] first, CellResult[][] second)
    {
        return first.Length == second.Length && first.Zip(second).All(pair =>
            pair.First.Length == pair.Second.Length &&
            pair.First.Zip(pair.Second).All(cells => SameCell(cells.First, cells.Second)));
    }

    private static bool SameCell(CellResult first, CellResult second)
    {
        return first.Text == second.Text && first.IsSpanning == second.IsSpanning &&
            first.IsPlaceholder == second.IsPlaceholder && SameBounds(first.Bounds, second.Bounds);
    }

    private static bool SameBounds(Bounds first, Bounds second)
    {
        return Math.Abs(first.Left - second.Left) <= GeometryTolerance &&
            Math.Abs(first.Right - second.Right) <= GeometryTolerance &&
            Math.Abs(first.Bottom - second.Bottom) <= GeometryTolerance &&
            Math.Abs(first.Top - second.Top) <= GeometryTolerance;
    }

    private static bool StrictlyContains(Bounds outer, Bounds inner)
    {
        return !SameBounds(outer, inner) && outer.Left <= inner.Left + GeometryTolerance &&
            outer.Right >= inner.Right - GeometryTolerance && outer.Bottom <= inner.Bottom + GeometryTolerance &&
            outer.Top >= inner.Top - GeometryTolerance;
    }

    private static bool Overlaps(Bounds first, Bounds second)
    {
        return Math.Min(first.Right, second.Right) - Math.Max(first.Left, second.Left) > GeometryTolerance &&
            Math.Min(first.Top, second.Top) - Math.Max(first.Bottom, second.Bottom) > GeometryTolerance;
    }

    private static Bounds Union(IEnumerable<Bounds> bounds)
    {
        var all = bounds.ToArray();
        return new(all.Min(bound => bound.Left), all.Min(bound => bound.Bottom),
            all.Max(bound => bound.Right), all.Max(bound => bound.Top));
    }
}
