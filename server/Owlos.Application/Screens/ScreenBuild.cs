namespace Owlos.Application;

/// <summary>
/// A screen as a controller would draw it itself (docs/PROTOCOL.md 8): the
/// layout's bytes and its key (their CRC32), and the settings' bytes and
/// their CRC32 - what the controller says it runs, in its PING. Values and
/// Histories are what only the server knows for it (8.2, 8.3), made only
/// while its controller's firmware holds a screen for the display: null when
/// they were not made, empty when the screen has none (no other controller's
/// value on it, no history). HistoriesFor and HistoriesAt say which histories they
/// are and when they were counted: they are counted again when the screen
/// shows others, or once Screens:GraphEveryMinutes have gone by.
/// </summary>
public sealed record ScreenBuild(byte[] Layout, uint Key, byte[] Settings, uint SettingsCrc)
{
    public byte[]? Values { get; init; }
    public uint ValuesCrc { get; init; }
    public byte[]? Histories { get; init; }
    public uint HistoriesCrc { get; init; }
    public IReadOnlyList<HistoryWanted> HistoriesFor { get; init; } = Array.Empty<HistoryWanted>();
    public DateTimeOffset HistoriesAt { get; init; }
}
