namespace Owlos.Protocol;

/// <summary>
/// The seqs one side has opened (docs/PROTOCOL.md 4): the highest, and which
/// of the 64 before it. A seq seen, or older than the window, is not opened
/// again - a copied packet cannot be played twice. Fresh is asked before
/// opening; Mark only after the tag opened, so a forged packet changes nothing.
/// </summary>
public sealed class ReplayWindow
{
    private const int Width = 64;

    private uint _highest;
    private ulong _seen;

    public uint Highest => _highest;

    public bool Fresh(uint seq)
    {
        if (seq == 0)
        {
            return false;
        }

        if (seq > _highest)
        {
            return true;
        }

        uint back = _highest - seq;
        if (back >= Width)
        {
            return false;
        }

        return (_seen & (1UL << (int)back)) == 0;
    }

    public void Mark(uint seq)
    {
        if (seq > _highest)
        {
            uint shift = seq - _highest;
            if (shift >= Width)
            {
                _seen = 0;
            }
            else
            {
                _seen <<= (int)shift;
            }

            _seen |= 1;
            _highest = seq;
            return;
        }

        _seen |= 1UL << (int)(_highest - seq);
    }
}
