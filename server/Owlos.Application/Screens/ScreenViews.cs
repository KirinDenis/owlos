using System.Globalization;
using Owlos.Domain;

namespace Owlos.Application;

/// <summary>The displays' views, made in one place.</summary>
public static class ScreenViews
{
    /// <summary>The display shows the latest picture.</summary>
    public const string Shown = "shown";

    /// <summary>The latest picture is on its way (or waits for the controller's next turn).</summary>
    public const string Sending = "sending";

    /// <summary>The controller is offline: the display keeps the last picture it got.</summary>
    public const string Offline = "offline";

    /// <summary>The controller does not run this wiring yet: its displays are another number there.</summary>
    public const string Wiring = "wiring";

    /// <summary>The controller reports over HTTPS only (made before the UDP protocol): no pictures reach it.</summary>
    public const string NoKey = "no_key";

    public const string ByController = "controller";
    public const string ByServer = "server";

    public static ScreenView Of(Thing t, Display d, Screen? screen, DrawnScreen? drawn, ShownScreen? shown, ScreenDrawing? drawing, bool online)
    {
        string zone = screen?.TimeZone ?? Screen.DefaultTimeZone;
        bool itself = drawing?.Itself == true;
        return new ScreenView(t.Id, t.Name, online, d.Device.Id, d.Device.Title, d.Driver.Id, d.Driver.Title, d.Width, d.Height, d.Round, d.Mono,
                              screen?.DashboardId, zone, ScreenZones.Find(zone) is not null, State(t, drawn, shown, online),
                              drawn is null ? "" : drawn.Frame.Crc.ToString("x8", CultureInfo.InvariantCulture), drawn?.At, drawn?.Frame.Bytes.Length,
                              shown is not null && shown.Crc != 0 ? shown.Since : null, itself ? ByController : ByServer,
                              drawing is { Built: true, Itself: false }, itself ? TwinOf(t, drawn) : "");
    }

    /// <summary>The version of what a twin draws from: the wiring's CRC, the layout's key, the settings' and the news' CRCs.</summary>
    private static string TwinOf(Thing t, DrawnScreen? drawn)
    {
        if (drawn?.Build is not ScreenBuild b)
        {
            return "";
        }

        return string.Join("-", ((uint)t.WiringCrc).ToString("x8", CultureInfo.InvariantCulture), b.Key.ToString("x8", CultureInfo.InvariantCulture),
                           b.SettingsCrc.ToString("x8", CultureInfo.InvariantCulture), b.ValuesCrc.ToString("x8", CultureInfo.InvariantCulture),
                           b.HistoriesCrc.ToString("x8", CultureInfo.InvariantCulture));
    }

    /// <summary>Shown, Sending, Offline, Wiring, NoKey, or the controller's refusal (ScreenFrames.TooBig, Unusable).</summary>
    public static string State(Thing t, DrawnScreen? drawn, ShownScreen? shown, bool online)
    {
        if (t.KeyBox is null)
        {
            return NoKey;
        }

        if (!online)
        {
            return Offline;
        }

        if (t.WiringCrc != t.BoardWiringCrc)
        {
            return Wiring;
        }

        if (shown is not null && shown.Problem.Length > 0)
        {
            return shown.Problem;
        }

        if (drawn is not null && shown is not null && (shown.Crc == drawn.Frame.Crc || (drawn.Build is { } b && shown.Crc == b.SettingsCrc)))
        {
            return Shown;
        }

        return Sending;
    }
}
