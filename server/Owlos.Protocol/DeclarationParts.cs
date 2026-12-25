namespace Owlos.Protocol;

/// <summary>
/// The parts of a DECLARE as they come: whole once every part of the same
/// count is in. A part that says another count starts the collection again,
/// and so does a new part 0: a controller sends its parts one after another
/// from 0, each once the one before has its ACK, so a part left from an
/// earlier declaration (its last part sent again after a lost ACK) never
/// mixes into the next one. The same part 0 again (sent again, late) changes
/// nothing.
/// </summary>
public sealed class DeclarationParts
{
    private readonly SortedDictionary<byte, DeclarePart> _parts = new SortedDictionary<byte, DeclarePart>();
    private byte _of;

    /// <summary>The whole declaration when this part was its last missing one; null while parts are missing.</summary>
    public IReadOnlyList<DeclaredValue>? Add(DeclarePart part)
    {
        bool sameFirst = part.Part == 0 && _parts.TryGetValue(0, out DeclarePart? first) && first.Parts == part.Parts
                         && first.Values.SequenceEqual(part.Values);
        if (part.Parts != _of || (part.Part == 0 && !sameFirst))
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
