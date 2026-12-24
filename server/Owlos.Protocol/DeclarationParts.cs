namespace Owlos.Protocol;

/// <summary>
/// The parts of a DECLARE as they come: whole once every part of the same
/// count is in. A part that says another count starts the collection again.
/// </summary>
public sealed class DeclarationParts
{
    private readonly SortedDictionary<byte, DeclarePart> _parts = new SortedDictionary<byte, DeclarePart>();
    private byte _of;

    /// <summary>The whole declaration when this part was its last missing one; null while parts are missing.</summary>
    public IReadOnlyList<DeclaredValue>? Add(DeclarePart part)
    {
        if (part.Parts != _of)
        {
            _parts.Clear();
            _of = part.Parts;
        }

        _parts[part.Part] = part;
        if (_parts.Count < _of)
        {
            return null;
        }

        List<DeclaredValue> values = new List<DeclaredValue>();
        foreach (DeclarePart p in _parts.Values)
        {
            values.AddRange(p.Values);
        }

        _parts.Clear();
        _of = 0;
        return values;
    }
}
