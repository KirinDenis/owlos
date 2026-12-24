namespace Owlos.Application;

/// <summary>
/// What a display shows, ready to draw (IScreenPainter): the display's size,
/// round or one-colour, the dashboard's grid of Columns by Rows with its
/// tiles, and the time where the display is (Zone, Now). A display with no
/// dashboard shows one clock tile on a grid of one.
/// </summary>
public sealed record ScreenPicture(int Width, int Height, bool Round, bool Mono, int Columns, int Rows, IReadOnlyList<PictureTile> Tiles,
                                   DateTimeOffset Now, TimeZoneInfo Zone)
{
    /// <summary>The time of day and the date where the display is.</summary>
    public DateTime Local => TimeZoneInfo.ConvertTime(Now, Zone).DateTime;

    /// <summary>Any moment in the display's local time.</summary>
    public DateTime LocalOf(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Zone).DateTime;
}
