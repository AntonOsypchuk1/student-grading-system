namespace SGS.Evidence;

// Assign a group to fragments without copying headers or changing their source spans.
internal sealed class StructuredBlockTracker
{
    private readonly Dictionary<string, int> _tableGroups = new(StringComparer.Ordinal);
    private int? _groupStartOffset;
    private bool _insideVisual;

    public int? GetGroup(string line, int offset, bool adjacent)
    {
        if (_insideVisual)
        {
            int? group = _groupStartOffset;
            if (line == StructuredEvidenceFormat.VisualEnd)
            {
                _insideVisual = false;
                _groupStartOffset = null;
            }

            return group;
        }

        if (StructuredEvidenceFormat.IsVisualMarker(line))
        {
            _insideVisual = true;
            _groupStartOffset = offset;
            return _groupStartOffset;
        }

        if (StructuredEvidenceFormat.TryGetTableId(line, out string id))
        {
            _groupStartOffset = offset;
            _tableGroups.TryAdd(id, offset);
            return _groupStartOffset;
        }

        if (StructuredEvidenceFormat.TryGetContinuation(line, out string continuationId, out string rootId))
        {
            int group = _tableGroups.GetValueOrDefault(rootId, offset);
            _tableGroups.TryAdd(continuationId, group);
            _groupStartOffset = group;
            return _groupStartOffset;
        }

        if (adjacent && _groupStartOffset.HasValue && line.StartsWith('|') && line.EndsWith('|'))
        {
            return _groupStartOffset;
        }

        _groupStartOffset = null;
        return null;
    }
}
