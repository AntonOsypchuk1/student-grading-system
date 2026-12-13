namespace SGS.DocumentProcessing.Services.Extraction.Tables;

internal static class TableNormalizer
{
    private const double MaxArtifactColumnWidth = 2.0;
    private const double CellBoundaryTolerance = 0.5;

    public static CellResult[][] Normalize(CellResult[][] rows)
    {
        int width = rows.Max(row => row.Length);
        if (rows.Any(row => row.Length != width))
        {
            throw new InvalidDataException("Nonrectangular candidate grid.");
        }

        var columns = Enumerable.Range(0, width).ToList();
        RemoveTrailingPadding(rows, columns);
        RemoveArtifactColumns(rows, columns);

        return rows.Select(row => columns.Select(index => NormalizeCell(row[index])).ToArray()).ToArray();
    }

    private static void RemoveTrailingPadding(CellResult[][] rows, List<int> columns)
    {
        // Keep meaningful empty slots within the grid.
        while (columns.Count > 2 && rows.All(row => row[columns[^1]].IsPadding))
        {
            columns.RemoveAt(columns.Count - 1);
        }
    }

    private static void RemoveArtifactColumns(CellResult[][] rows, List<int> columns)
    {
        foreach (int column in columns.Skip(1).Take(columns.Count - 2).ToArray())
        {
            if (rows.All(row => IsArtifactCell(row[column - 1], row[column], row[column + 1])))
            {
                columns.Remove(column);
            }
        }
    }

    private static bool IsArtifactCell(CellResult previous, CellResult current, CellResult next)
    {
        var bounds = current.Bounds;
        return bounds.HasGeometry && bounds.Right - bounds.Left <= MaxArtifactColumnWidth &&
            string.IsNullOrWhiteSpace(current.Text) && !current.IsSpanning && !current.IsPlaceholder &&
            previous.Bounds.HasGeometry && next.Bounds.HasGeometry &&
            Math.Abs(previous.Bounds.Right - bounds.Left) <= CellBoundaryTolerance &&
            Math.Abs(bounds.Right - next.Bounds.Left) <= CellBoundaryTolerance;
    }

    private static CellResult NormalizeCell(CellResult cell)
    {
        string text = string.Join("\n", ExtractionTextUtilities.Normalize(cell.Text)
            .Split('\n').Select(line => line.Trim())).Trim();
        return cell with { Text = text };
    }
}
