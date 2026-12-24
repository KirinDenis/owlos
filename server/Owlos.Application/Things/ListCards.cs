using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/cards: all my things, each with every property it reported
/// - the panel's first screen in one call (GET /api/things is the same list
/// without the properties). A thing's properties come in its wiring's order,
/// as the person wired its devices: the list heads a card with the first of
/// each unit, so a room's own thermometer goes before one warmed by its board.
/// </summary>
public sealed class ListCards
{
    private readonly Accounts _accounts;
    private readonly ThingsOptions _options;

    public ListCards(Accounts accounts, IOptions<ThingsOptions> options)
    {
        _accounts = accounts;
        _options = options.Value;
    }

    public async Task<Result<IReadOnlyList<ThingCardView>>> Handle(Authed me)
    {
        IReadOnlyList<Thing> things = await _accounts.Things.ListOf(me.User.Id);
        ILookup<Guid, ThingProperty> properties = (await _accounts.Things.PropertiesOf(me.User.Id)).ToLookup(p => p.ThingId);
        DateTimeOffset now = _accounts.Now;
        List<ThingCardView> cards = new List<ThingCardView>();
        foreach (Thing t in things)
        {
            List<ThingProperty> mine = InWiringOrder(t, properties[t.Id]);
            cards.Add(new ThingCardView(ThingViews.Of(t, now, _options.Online, mine), mine.Select(ThingViews.Of).ToList()));
        }

        return Result<IReadOnlyList<ThingCardView>>.Success(cards);
    }

    /// <summary>The devices' properties in the wiring's order; then those of no device of it (its health, a device gone).</summary>
    public static List<ThingProperty> InWiringOrder(Thing t, IEnumerable<ThingProperty> properties)
    {
        List<string> devices = t.Wiring.Select(d => d.Id).ToList();
        return properties
            .OrderBy(p => Place(devices, p.Driver))
            .ThenBy(p => p.Driver, StringComparer.Ordinal)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static int Place(List<string> devices, string device)
    {
        int i = devices.IndexOf(device);
        return i >= 0 ? i : devices.Count;
    }
}
