using Microsoft.Extensions.Options;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// POST /api/builds/{id}/send: my finished build over the air to its controller (docs/PROTOCOL.md 12). The controller is
/// online, of the build's chip, and takes this server's firmware - the signer it was given over USB is this server's; it
/// does not run that firmware already nor a newer OWLOS, and none is on its way to it. The update waits for the controller's session,
/// which sends it (BoardFirmware); what comes of it is the update's state.
/// </summary>
public sealed class SendFirmware
{
    public static readonly Error NotDone = new(Errors.Conflict, "It is not built yet: wait for its build.");

    public static readonly Error ThingGone = new(Errors.NotFound, "Its controller is no longer here.");

    public static readonly Error Gone = new(Errors.NotFound, "Its firmware is no longer on this server: build it again.");

    public static readonly Error Offline = new(Errors.Conflict, "Its controller is offline: send it once it is online.");

    public static readonly Error NoSigner =
        new(Errors.Conflict, "It takes no firmware over the air yet: write a firmware to it over USB once, from this panel - that gives it this server's signer.");

    public static readonly Error OtherSigner =
        new(Errors.Conflict, "It takes firmware signed by another server: write a firmware to it over USB once, from this panel, to give it this server's signer.");

    public static readonly Error RunsIt = new(Errors.Conflict, "It runs this firmware already.");

    public static Error Older(string runs) =>
        new(Errors.Conflict, $"Its controller runs a newer OWLOS ({runs}), and takes no older one over the air: an older one goes to it over USB.");

    public static readonly Error OnItsWay = new(Errors.Conflict, "A firmware is on its way to it already: wait for it.");

    public static Error OtherChip(string chip, string built) => new(Errors.Conflict, $"Its controller is an {chip} now, and this firmware is for the {built}.");

    private readonly Accounts _accounts;
    private readonly GetBuild _get;
    private readonly IFirmwareBuilder _builder;
    private readonly IFirmwareUpdates _updates;
    private readonly FirmwareSigner _signer;
    private readonly ThingsOptions _things;

    public SendFirmware(Accounts accounts, GetBuild get, IFirmwareBuilder builder, IFirmwareUpdates updates, FirmwareSigner signer,
                        IOptions<ThingsOptions> things)
    {
        _accounts = accounts;
        _get = get;
        _builder = builder;
        _updates = updates;
        _signer = signer;
        _things = things.Value;
    }

    public async Task<Result<UpdateView>> Handle(Authed me, Guid id)
    {
        FirmwareBuild? b = await _get.Mine(me, id);
        if (b is null)
        {
            return GetBuild.NoSuchBuild;
        }

        if (b.State != BuildState.Done)
        {
            return NotDone;
        }

        Thing? t = await ThingViews.Mine(_accounts, me, b.ThingId);
        if (t is null)
        {
            return ThingGone;
        }

        if (_builder.FileOf(b.Key, FirmwareBuild.AppFile) is null)
        {
            return Gone;
        }

        DateTimeOffset now = _accounts.Now;
        if (!t.IsOnline(now, _things.Online))
        {
            return Offline;
        }

        if (t.Chip != b.Chip)
        {
            return OtherChip(t.Chip, b.Chip);
        }

        if (t.Signer.Length == 0)
        {
            return NoSigner;
        }

        if (t.Signer != _signer.Fingerprint)
        {
            return OtherSigner;
        }

        if (t.Firmware == b.Version)
        {
            return RunsIt;
        }

        if (FirmwareSignature.Older(b.Version, t.Firmware))
        {
            return Older(t.Firmware);
        }

        FirmwareUpdate? last = await _updates.LastOf(t.Id);
        if (last is not null && !last.Over)
        {
            // one its session sends now is that session's to end, however long it takes: a slow link may take more than Fresh
            if (last.State == UpdateState.Sending || now - last.Created < FirmwareUpdate.Fresh)
            {
                return OnItsWay;
            }

            // it waited too long, or its controller never came back with it
            last.Fail("A newer one was sent in its place.", now);
            await _updates.Save(last);
            BoardFirmware.Tell(_accounts.Live, last, now);
        }

        FirmwareUpdate u = FirmwareUpdate.Ask(_accounts.NewId(), me.User.Id, t.Id, b.Id, b.Version, t.Firmware, b.Size, now);
        await _updates.Add(u);
        BoardFirmware.Tell(_accounts.Live, u, now);
        return Result<UpdateView>.Success(UpdateView.Of(u));
    }
}
