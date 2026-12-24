namespace Owlos.Application;

/// <summary>GET /api/catalog: the same for everyone and for the server's whole run, so it is made once.</summary>
public sealed class GetCatalog
{
    private readonly CatalogView _view;

    public GetCatalog(Catalog catalog)
    {
        _view = CatalogView.Of(catalog);
    }

    public CatalogView Handle() => _view;
}
