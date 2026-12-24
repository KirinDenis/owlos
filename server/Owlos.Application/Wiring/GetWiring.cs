using Owlos.Domain;

namespace Owlos.Application;

/// <summary>GET /api/things/{id}/wiring: what is wired to my controller, and whether it runs it.</summary>
public sealed class GetWiring
{
    private readonly Accounts _accounts;
    private readonly Catalog _catalog;

    public GetWiring(Accounts accounts, Catalog catalog)
    {
        _accounts = accounts;
        _catalog = catalog;
    }

    public async Task<Result<WiringView>> Handle(Authed me, Guid id)
    {
        Thing? t = await ThingViews.Mine(_accounts, me, id);
        if (t is null)
        {
            return ThingViews.NoSuchThing;
        }

        return Result<WiringView>.Success(WiringViews.Of(t, _catalog));
    }
}
