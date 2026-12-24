namespace Owlos.Application;

/// <summary>
/// The pictures of the displays, in memory (after a restart they are drawn
/// again): the latest one drawn for each display (ScreenDrawer puts it), and
/// the one its controller says it shows (the session tells it). A display's
/// session sends the drawn picture when the two differ - or, to a controller
/// that draws the display itself, the picture's settings (DrawnScreen.Build).
/// </summary>
public sealed class ScreenFrames
{
    public const string TooBig = "too_big";
    public const string Unusable = "unusable";

    private readonly object _lock = new();
    private readonly Dictionary<(Guid, string), DrawnScreen> _drawn = new();
    private readonly Dictionary<(Guid, string), ShownScreen> _shown = new();
    private readonly Dictionary<(Guid, string), ScreenDrawing> _drawing = new();

    /// <summary>The key of a value on a screen, in DrawnScreen.Shows.</summary>
    public static string ValueKey(Guid thingId, string driver, string name) => $"{thingId:N}/{driver}.{name}";

    /// <summary>The key of a controller whose values are on a screen: its going offline changes them.</summary>
    public static string ThingKey(Guid thingId) => thingId.ToString("N");

    public DrawnScreen? Drawn(Guid thingId, string deviceId)
    {
        lock (_lock)
        {
            return _drawn.TryGetValue((thingId, deviceId), out DrawnScreen? d) ? d : null;
        }
    }

    public void Put(DrawnScreen screen)
    {
        lock (_lock)
        {
            (Guid, string) key = (screen.ThingId, screen.DeviceId);
            if (_drawn.TryGetValue(key, out DrawnScreen? before)
                && (before.Frame.Crc != screen.Frame.Crc || before.Build?.SettingsCrc != screen.Build?.SettingsCrc)
                && _shown.TryGetValue(key, out ShownScreen? shown) && shown.Problem.Length > 0)
            {
                // A new picture: the controller may take this one.
                _shown[key] = shown with { Problem = "" };
            }

            _drawn[key] = screen;
        }
    }

    public ShownScreen? Shown(Guid thingId, string deviceId)
    {
        lock (_lock)
        {
            return _shown.TryGetValue((thingId, deviceId), out ShownScreen? s) ? s : null;
        }
    }

    /// <summary>The controller says the display shows this frame (0: none yet); Since moves only when the frame is another.</summary>
    public void Shows(Guid thingId, string deviceId, uint crc, DateTimeOffset now)
    {
        lock (_lock)
        {
            (Guid, string) key = (thingId, deviceId);
            if (_shown.TryGetValue(key, out ShownScreen? s) && s.Crc == crc)
            {
                return;
            }

            _shown[key] = new ShownScreen(crc, now, s?.Problem ?? "");
        }
    }

    /// <summary>Who draws the display, as its controller's session found it last; null: no session has said yet.</summary>
    public ScreenDrawing? Drawing(Guid thingId, string deviceId)
    {
        lock (_lock)
        {
            return _drawing.TryGetValue((thingId, deviceId), out ScreenDrawing? d) ? d : null;
        }
    }

    public void Draws(Guid thingId, string deviceId, ScreenDrawing drawing)
    {
        lock (_lock)
        {
            _drawing[(thingId, deviceId)] = drawing;
        }
    }

    /// <summary>The controller would not take the picture drawn last (TooBig, Unusable): it is not sent again until another is drawn.</summary>
    public void Refused(Guid thingId, string deviceId, string problem, DateTimeOffset now)
    {
        lock (_lock)
        {
            (Guid, string) key = (thingId, deviceId);
            ShownScreen s = _shown.TryGetValue(key, out ShownScreen? was) ? was : new ShownScreen(0, now, "");
            _shown[key] = s with { Problem = problem };
        }
    }

    /// <summary>The pictures of a controller's displays that are no longer in its wiring (all of them, for none).</summary>
    public void ForgetAllBut(Guid thingId, IReadOnlyCollection<string> deviceIds)
    {
        lock (_lock)
        {
            foreach ((Guid, string) key in _drawn.Keys.Where(k => k.Item1 == thingId && !deviceIds.Contains(k.Item2)).ToList())
            {
                _drawn.Remove(key);
            }

            foreach ((Guid, string) key in _shown.Keys.Where(k => k.Item1 == thingId && !deviceIds.Contains(k.Item2)).ToList())
            {
                _shown.Remove(key);
            }

            foreach ((Guid, string) key in _drawing.Keys.Where(k => k.Item1 == thingId && !deviceIds.Contains(k.Item2)).ToList())
            {
                _drawing.Remove(key);
            }
        }
    }

    /// <summary>Every picture drawn, for the screens' worker.</summary>
    public IReadOnlyList<DrawnScreen> All
    {
        get
        {
            lock (_lock)
            {
                return _drawn.Values.ToList();
            }
        }
    }
}
