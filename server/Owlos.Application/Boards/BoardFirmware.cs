using System.Globalization;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A firmware over the air (docs/PROTOCOL.md 12), the server's side of a controller's session: Next gives the session the
/// update waiting for its controller, signed; Keep keeps what the session made of it and tells the panel; Reached, at a
/// session's first sealed packet, says what came of one written - the controller came back with it and reached the server
/// (running), or came back with another (it went back).
/// </summary>
public sealed class BoardFirmware
{
    /// <summary>The controller refused its START.</summary>
    public const string NoRoom = "The controller would not take it: it takes no firmware over the air from this server, or has no room for it.";

    /// <summary>Its DONE was answered "unusable": not an app the controller runs.</summary>
    public const string NotAnApp = "The controller would not take it: it is not an app it can run.";

    /// <summary>Its DONE was answered "unsigned": the signature did not hold on the controller.</summary>
    public const string Unsigned = "Its signature did not hold on the controller: it was not taken.";

    /// <summary>Its DONE was answered "older": the controller runs a newer OWLOS.</summary>
    public const string Older = "The controller would not take it: it is an older OWLOS than the one it runs. An older one goes to it over USB.";

    private readonly Accounts _accounts;
    private readonly IFirmwareUpdates _updates;
    private readonly IFirmwareBuilds _builds;
    private readonly IFirmwareBuilder _builder;
    private readonly FirmwareSigner _signer;

    public BoardFirmware(Accounts accounts, IFirmwareUpdates updates, IFirmwareBuilds builds, IFirmwareBuilder builder, FirmwareSigner signer)
    {
        _accounts = accounts;
        _updates = updates;
        _builds = builds;
        _builder = builder;
        _signer = signer;
    }

    /// <summary>The firmware waiting for this controller, its bytes signed; null when none waits, or the one waiting can no longer go.</summary>
    public async Task<FirmwareOut?> Next(Thing t, DateTimeOffset now)
    {
        FirmwareUpdate? u = await _updates.LastOf(t.Id);
        // one being sent when a session ended goes again from the start
        if (u is null || u.State is not (UpdateState.Waiting or UpdateState.Sending))
        {
            return null;
        }

        if (now - u.Created >= FirmwareUpdate.Fresh)
        {
            u.Fail($"It waited over {(int)FirmwareUpdate.Fresh.TotalMinutes} minutes for its controller: send it again.", now);
            await Keep(u, now);
            return null;
        }

        if (t.Firmware == u.Version)
        {
            u.Ran("It ran this firmware already.", now);
            await Keep(u, now);
            return null;
        }

        if (t.Signer != _signer.Fingerprint)
        {
            u.Refuse("It no longer takes this server's firmware: give it this server's signer over USB, then send it again.", now);
            await Keep(u, now);
            return null;
        }

        if (FirmwareSignature.Older(u.Version, t.Firmware))
        {
            u.Refuse(SendFirmware.Older(t.Firmware).Message, now);   // a newer one went to it over USB since
            await Keep(u, now);
            return null;
        }

        FirmwareBuild? b = await _builds.ById(u.BuildId);
        byte[]? bytes = b is null ? null : await _builder.Read(b.Key, FirmwareBuild.AppFile);
        if (bytes is null)
        {
            u.Fail(SendFirmware.Gone.Message, now);
            await Keep(u, now);
            return null;
        }

        return new FirmwareOut(u, bytes, _signer.PublicKey, _signer.Sign(bytes, t.Id));
    }

    /// <summary>Kept as the session left it, and the panel told.</summary>
    public async Task Keep(FirmwareUpdate u, DateTimeOffset now)
    {
        await _updates.Save(u);
        Tell(_accounts.Live, u, now);
    }

    /// <summary>A session works: a firmware written to the controller before is running now - or it came back with another, and went back.</summary>
    public async Task Reached(Thing t, DateTimeOffset now)
    {
        FirmwareUpdate? u = await _updates.LastOf(t.Id);
        if (u is null || u.State != UpdateState.Written)
        {
            return;
        }

        if (t.Firmware == u.Version)
        {
            u.Ran("", now);
        }
        else
        {
            u.WentBackTo($"It came back with {t.Firmware}: the new firmware did not reach the server in time, and the controller went back to the one before.", now);
        }

        await Keep(u, now);
    }

    /// <summary>The update's news for the panel and for the controller's session: its state, and how many bytes the controller has.</summary>
    public static void Tell(LiveHub live, FirmwareUpdate u, DateTimeOffset now) =>
        live.Publish(new LiveEvent(LiveKind.Update, u.OwnerId, u.ThingId, u.Sent.ToString(CultureInfo.InvariantCulture), u.Id.ToString(),
                                   UpdateView.StateWord(u.State), now));
}
