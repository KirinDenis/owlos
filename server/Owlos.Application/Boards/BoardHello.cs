using Microsoft.Extensions.Logging;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>
/// A controller's HELLO (docs/PROTOCOL.md 5), the server's side of it: Find
/// the controller the HELLO names and its secret, and - once the gateway has
/// opened the HELLO with it - Accept it: a HELLO not later than the last one
/// is refused, so a copied HELLO cannot end a live session. Accepting ends
/// the controller's previous link (it restarted, or it came back) and opens
/// a new one.
/// </summary>
public sealed class BoardHello
{
    private readonly Accounts _accounts;
    private readonly ILinks _links;
    private readonly IBoardKeys _keys;
    private readonly ILogger<BoardHello> _log;

    public BoardHello(Accounts accounts, ILinks links, IBoardKeys keys, ILogger<BoardHello> log)
    {
        _accounts = accounts;
        _links = links;
        _keys = keys;
        _log = log;
    }

    /// <summary>The controller and its secret, or the error the gateway answers with.</summary>
    public async Task<(HelloKey? Key, ErrorCode Error)> Find(Guid id)
    {
        Thing? t = await _accounts.Things.ById(id);
        if (t is null)
        {
            return (null, ErrorCode.UnknownController);
        }

        User? owner = await _accounts.Users.ById(t.OwnerId);
        if (owner is not { IsActive: true })
        {
            return (null, ErrorCode.Refused);
        }

        if (t.KeyBox is null)
        {
            // A thing made before the UDP protocol has no secret: a new token gives it one.
            return (null, ErrorCode.WrongKey);
        }

        byte[]? secret = _keys.Open(t.Id, t.KeyBox);
        if (secret is null)
        {
            _log.LogError("The key box of thing {Thing} does not open: was the pepper changed?", t.Id);
            return (null, ErrorCode.WrongKey);
        }

        return (new HelloKey(t, secret), 0);
    }

    /// <summary>The opened HELLO; null when it is not later than the last accepted one (ERROR 4).</summary>
    public async Task<HelloTaken?> Accept(Thing t, Hello h, Guid? gatewayId)
    {
        long previousBoot = t.HelloBoot;
        bool heardBefore = t.HelloCount > 0;
        if (!t.TakeHello(h.Boot, h.Count))
        {
            return null;
        }

        DateTimeOffset now = _accounts.Now;
        // A restart is a new boot after one the server knew: the very first HELLO (or the first after a new key) is none.
        bool restarted = heardBefore && h.Boot != previousBoot;
        ThingLink? open = await _links.OpenOf(t.Id);
        if (open is not null)
        {
            open.End(now, restarted ? LinkEnd.Restarted : LinkEnd.Rejoined);
            await _links.Update(open);
        }

        string reset = ResetReason.Of(h.Reset);
        t.Introduced(Label(h.Chip), Label(h.Firmware), Label(h.Board), Mac(h.Mac), reset, h.SignerText, now);
        t.Runs(h.Wiring);
        ThingLink link = ThingLink.Open(t.Id, now, h.Boot, restarted, restarted ? reset : "", t.Firmware, gatewayId);
        await _links.Add(link);

        IReadOnlyList<DeclaredValue> declared = Array.Empty<DeclaredValue>();
        bool declareNow = true;
        if (h.Declared != 0 && h.Declared == t.DeclaredCrc && t.Declared.Length > 0)
        {
            declared = Declaration.FromEntries(t.Declared);
            declareNow = false;
        }

        await _accounts.Things.SaveHello(t);
        _accounts.Live.Publish(new LiveEvent(LiveKind.Online, t.OwnerId, t.Id, "", "", "udp", now));
        return new HelloTaken(t, link, declared, declareNow);
    }

    /// <summary>A word the controller says of itself, as a label: printable, trimmed, 40 characters at most.</summary>
    public static string Label(string s)
    {
        string text = new string(s.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text.Length <= ReportThing.MaxLabelLength ? text : text[..ReportThing.MaxLabelLength];
    }

    public static string Mac(byte[] mac) => string.Join(":", mac.Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture)));
}
