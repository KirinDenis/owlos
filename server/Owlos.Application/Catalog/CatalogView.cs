namespace Owlos.Application;

/// <summary>GET /api/catalog: the chips, the drivers and the boards the server knows - what the wiring form offers.</summary>
public sealed record CatalogView(IReadOnlyList<ChipView> Chips, IReadOnlyList<CatalogDriver> Drivers, IReadOnlyList<CatalogBoard> Boards)
{
    public static CatalogView Of(Catalog catalog)
    {
        List<ChipView> chips = new List<ChipView>();
        foreach (CatalogChip c in catalog.Chips)
        {
            HashSet<int> inputOnly = PinSet.Parse(c.InputOnly);
            HashSet<int> analog = PinSet.Parse(c.Analog);
            HashSet<int> analogOnly = PinSet.Parse(c.AnalogOnly);
            HashSet<int> pwm = PinSet.Parse(c.Pwm);
            List<ChipPinView> pins = new List<ChipPinView>();
            foreach (int gpio in PinSet.Parse(c.Gpio).Order())
            {
                string? why = c.Reserved.FirstOrDefault(r => PinSet.Parse(r.Pins).Contains(gpio))?.Why;
                List<CatalogNote> notes = c.Notes.Where(n => PinSet.Parse(n.Pins).Contains(gpio)).ToList();
                pins.Add(new ChipPinView(gpio, c.NameOf(gpio), inputOnly.Contains(gpio), analog.Contains(gpio) || analogOnly.Contains(gpio),
                                         analogOnly.Contains(gpio), pwm.Contains(gpio), why, Joined(notes)));
            }

            chips.Add(new ChipView(c.Id, c.Title, c.Partner, pins, c.I2c));
        }

        return new CatalogView(chips, catalog.Drivers, catalog.Boards);
    }

    /// <summary>The notes of a pin as one sentence each, or null when it has none.</summary>
    private static string? Joined(IEnumerable<CatalogNote> notes)
    {
        List<string> words = notes.Select(n => n.Note).ToList();
        return words.Count == 0 ? null : string.Join("; ", words);
    }
}
