namespace SGS.Grading;

// Assign a group to fragments without copying headers or changing their source spans.
internal sealed class StructuredBlockTracker
{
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

        if (StructuredEvidenceFormat.IsTableMarker(line))
        {
            _groupStartOffset = offset;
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
