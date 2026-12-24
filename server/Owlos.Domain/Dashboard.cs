namespace Owlos.Domain;

/// <summary>
/// A page of a person's own (docs/ARCHITECTURE.md 7): the values they chose,
/// as tiles on a grid of Columns columns. The same page opens in a browser,
/// full screen on a tablet on the wall, or on a display the server draws it
/// for (Screen).
/// </summary>
public sealed class Dashboard
{
    public const int MaxTiles = 48;
    public const int MaxColumns = 12;
    public const int MaxRows = 24;
    public const int MaxPerPerson = 32;
    public const int MaxTitle = 80;
    public const int DefaultColumns = 4;

    public Guid Id { get; }
    public Guid OwnerId { get; }
    public string Name { get; private set; }
    public int Columns { get; private set; }
    public IReadOnlyList<DashboardTile> Tiles { get; private set; }
    public DateTimeOffset Created { get; }
    public DateTimeOffset Updated { get; private set; }

    public Dashboard(Guid id, Guid ownerId, string name, int columns, IReadOnlyList<DashboardTile> tiles, DateTimeOffset created, DateTimeOffset updated)
    {
        Id = id;
        OwnerId = ownerId;
        Name = name;
        Columns = columns;
        Tiles = tiles;
        Created = created;
        Updated = updated;
    }

    public static Dashboard Make(Guid id, Guid ownerId, string name, int columns, IReadOnlyList<DashboardTile> tiles, DateTimeOffset now) =>
        new(id, ownerId, name, columns, tiles, now, now);

    /// <summary>The page as the person saved it, already checked (DashboardCheck).</summary>
    public void Change(string name, int columns, IReadOnlyList<DashboardTile> tiles, DateTimeOffset now)
    {
        Name = name;
        Columns = columns;
        Tiles = tiles;
        Updated = now;
    }

    /// <summary>How many rows the tiles take.</summary>
    public int Rows => Tiles.Count == 0 ? 1 : Tiles.Max(t => t.Y + t.H);
}
