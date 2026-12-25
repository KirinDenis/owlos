using Owlos.Domain;

namespace Owlos.Application;

/// <summary>
/// The rules of a dashboard (docs/ARCHITECTURE.md 7), checked before it is
/// kept: a name; 1 to Dashboard.MaxColumns columns; at most Dashboard.MaxTiles
/// tiles, each on the grid (Dashboard.MaxRows rows) and none on another; a
/// tile that shows a value names a value one of the person's controllers has,
/// of a type the tile can show - a gauge a number between its Min and Max, a
/// graph a number or a switch over 1 hour to the readings' life, a switch a
/// value the person may set. A text says something. The first problem is
/// said, with the tile's number, so the person can find it. With keepGone (the
/// screen editor's draft), a tile whose value is gone - its controller no longer
/// here, or no such value now - is kept as it names it and said in Gone, so a
/// saved screen that has one is drawn as its display draws it; what does not
/// hang on the value (a gauge's ends, a graph's span) is checked all the same.
/// </summary>
public static class DashboardCheck
{
    public static DashboardChecked Check(DashboardRequest r, IReadOnlyDictionary<Guid, Thing> things, ILookup<Guid, ThingProperty> properties, int maxHours,
                                         bool keepGone = false)
    {
        if (!DisplayName.TryNormalize(r.Name, "", out string name) || name.Length == 0)
        {
            return DashboardChecked.Refused($"The dashboard's name: 1 to {DisplayName.MaxLength} characters.");
        }

        int columns = r.Columns ?? Dashboard.DefaultColumns;
        if (columns < 1 || columns > Dashboard.MaxColumns)
        {
            return DashboardChecked.Refused($"A dashboard is 1 to {Dashboard.MaxColumns} columns wide.");
        }

        IReadOnlyList<TileRequest> asked = r.Tiles ?? Array.Empty<TileRequest>();
        if (asked.Count > Dashboard.MaxTiles)
        {
            return DashboardChecked.Refused($"A dashboard has {Dashboard.MaxTiles} tiles at most.");
        }

        bool[,] taken = new bool[columns, Dashboard.MaxRows];
        List<DashboardTile> tiles = new List<DashboardTile>();
        string? gone = null;
        for (int i = 0; i < asked.Count; i++)
        {
            TileRequest t = asked[i];
            string which = $"Tile {i + 1}";
            string kind = (t.Kind ?? "").Trim();
            if (!TileKind.All.Contains(kind))
            {
                return DashboardChecked.Refused($"{which}: a tile is one of {string.Join(", ", TileKind.All)}.");
            }

            // as differences: X and W near int.MaxValue would overflow a sum and pass
            if (t.W < 1 || t.H < 1 || t.X < 0 || t.Y < 0 || t.W > columns - t.X || t.H > Dashboard.MaxRows - t.Y)
            {
                return DashboardChecked.Refused($"{which} is off the grid: {columns} columns, {Dashboard.MaxRows} rows.");
            }

            for (int x = t.X; x < t.X + t.W; x++)
            {
                for (int y = t.Y; y < t.Y + t.H; y++)
                {
                    if (taken[x, y])
                    {
                        return DashboardChecked.Refused($"{which} lies on another tile.");
                    }

                    taken[x, y] = true;
                }
            }

            string title = (t.Title ?? "").Trim();
            if (title.Length > Dashboard.MaxTitle || title.Any(char.IsControl))
            {
                return DashboardChecked.Refused($"{which}: a title is {Dashboard.MaxTitle} characters at most, letters and signs.");
            }

            if (!TileKind.ShowsValue(kind))
            {
                if (kind == TileKind.Text && title.Length == 0)
                {
                    return DashboardChecked.Refused($"{which}: a text tile says something - write it as its title.");
                }

                tiles.Add(new DashboardTile(kind, t.X, t.Y, t.W, t.H, title, null, "", "", null, null, 0));
                continue;
            }

            ThingProperty? p = Value(t, things, properties);
            if (p is null)
            {
                string none = $"{which} shows a value none of your controllers has: choose it again.";
                if (!keepGone || !Named(t))
                {
                    return DashboardChecked.Refused(none);
                }

                gone ??= none;
            }

            double? min = null;
            double? max = null;
            int hours = 0;
            if (kind == TileKind.Gauge)
            {
                if (p is not null && p.Type is not (PropertyType.Int or PropertyType.Float))
                {
                    return DashboardChecked.Refused($"{which}: a gauge shows a number.");
                }

                if (t.Min is not { } lo || t.Max is not { } hi || !double.IsFinite(lo) || !double.IsFinite(hi) || lo >= hi)
                {
                    return DashboardChecked.Refused($"{which}: a gauge needs its two ends, the lower smaller than the upper.");
                }

                min = lo;
                max = hi;
            }
            else if (kind == TileKind.Graph)
            {
                if (p is not null && p.Type == PropertyType.Text)
                {
                    return DashboardChecked.Refused($"{which}: a graph shows a number or a switch, not a text.");
                }

                hours = t.Hours ?? 24;
                if (hours < 1 || hours > maxHours)
                {
                    return DashboardChecked.Refused($"{which}: a graph spans 1 to {maxHours} hours.");
                }
            }
            else if (kind == TileKind.Switch && p is not null && p.Access != PropertyAccess.Write)
            {
                return DashboardChecked.Refused($"{which}: only a value the controller lets you set can be a switch.");
            }

            if (p is null)
            {
                tiles.Add(new DashboardTile(kind, t.X, t.Y, t.W, t.H, title, t.Thing, t.Driver!, t.Name!, min, max, hours));
                continue;
            }

            tiles.Add(new DashboardTile(kind, t.X, t.Y, t.W, t.H, title, p.ThingId, p.Driver, p.Name, min, max, hours));
        }

        return new DashboardChecked(null, name, columns, tiles, gone);
    }

    /// <summary>Whether the tile names a value at all: a controller, a device and a value by their ids.</summary>
    private static bool Named(TileRequest t)
    {
        return t.Thing is not null && PropertyId.IsValid(t.Driver) && PropertyId.IsValid(t.Name);
    }

    /// <summary>The value the tile names, when it is one of a controller of the person's.</summary>
    private static ThingProperty? Value(TileRequest t, IReadOnlyDictionary<Guid, Thing> things, ILookup<Guid, ThingProperty> properties)
    {
        if (t.Thing is not { } id || !things.ContainsKey(id) || !PropertyId.IsValid(t.Driver) || !PropertyId.IsValid(t.Name))
        {
            return null;
        }

        return properties[id].FirstOrDefault(p => p.Driver == t.Driver && p.Name == t.Name);
    }
}
