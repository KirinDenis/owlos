using Owlos.Application;

namespace Owlos.Server.Boards;

/// <summary>
/// What the sessions call: the controllers' use cases, their firmware over the
/// air, the things, the pictures drawn for their displays and the catalog that
/// says which devices are displays, the news, the clock, the logs - one object
/// for the DI container to fill.
/// </summary>
public sealed record BoardParts(BoardHello Hello, BoardDeclare Declare, BoardReport Report, BoardPing Ping, BoardGone Gone, BoardWiring Wiring,
                                BoardFirmware Firmware, IThings Things, ScreenFrames Frames, Catalog Catalog, LiveHub Live, IClock Clock,
                                ILoggerFactory Logs);
