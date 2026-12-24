using Microsoft.Extensions.Options;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// GET /api/things/cards: all my things, each with every property it reported
/// - the panel's first screen in one call (GET /api/things is the same list
/// without the properties).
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
            List<ThingProperty> mine = properties[t.Id].ToList();
            cards.Add(new ThingCardView(ThingViews.Of(t, now, _options.Online, mine), mine.Select(ThingViews.Of).ToList()));
        }

        return Result<IReadOnlyList<ThingCardView>>.Success(cards);
    }
}
