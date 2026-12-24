using Owlos.Domain;

namespace Owlos.Application;

/// <summary>The wiring as the panel sees it, made in one place.</summary>
public static class WiringViews
{
    public static DeviceView Of(WiringDevice d) =>
        new(d.Id,
            d.Driver,
            d.Title,
            d.Place == WiringDevice.PartnerPins ? WiringCheck.Partner : WiringCheck.Own,
            d.Pins.ToDictionary(p => p.Role, p => p.Gpio),
            d.Options.ToDictionary(o => o.Key, o => o.Value));

    public static DeviceRequest Request(WiringDevice d)
    {
        DeviceView v = Of(d);
        return new DeviceRequest(v.Id, v.Driver, v.Title, v.Place, v.Pins, v.Options);
    }

    /// <summary>The thing's wiring with its notes, checked again against the catalog of now.</summary>
    public static WiringView Of(Thing t, Catalog catalog)
    {
        IReadOnlyList<WiringNote> notes = Array.Empty<WiringNote>();
        if (t.Chip.Length > 0 && t.Wiring.Count > 0)
        {
            notes = WiringCheck.Check(catalog, t.Chip, t.Wiring.Select(Request).ToList()).Notes;
        }

        return new WiringView(t.Chip, ChipSaid(t), t.Wiring.Select(Of).ToList(), notes, t.WiringCrc, t.BoardWiringCrc, t.WiringCrc == t.BoardWiringCrc);
    }

    /// <summary>The controller has said its chip in a HELLO: its MAC is known.</summary>
    public static bool ChipSaid(Thing t) => t.Mac.Length > 0;
}
