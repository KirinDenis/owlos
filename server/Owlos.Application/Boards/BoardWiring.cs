using System.Globalization;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>The wiring a controller got: it said, at the end of the transfer, that it keeps it (DONE, result 0).</summary>
public sealed class BoardWiring
{
    private readonly Accounts _accounts;

    public BoardWiring(Accounts accounts)
    {
        _accounts = accounts;
    }

    public async Task Taken(Thing t, long crc)
    {
        t.Runs(crc);
        t.Heard(_accounts.Now);
        await _accounts.Things.SaveBoardSide(t);
        _accounts.Live.Publish(new LiveEvent(LiveKind.WiringTaken, t.OwnerId, t.Id, "", "", crc.ToString(CultureInfo.InvariantCulture), _accounts.Now));
    }
}
