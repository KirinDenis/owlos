using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.FakeBoard;
using Owlos.Protocol;
using Owlos.Server.Boards;

namespace Owlos.Tests;

/// <summary>
/// The UDP gateway on a free port of 127.0.0.1, its stores in memory, the
/// clock running in real time, and boards (BoardClient) that talk to it over
/// real UDP. PINGs every second, so a test sees one soon. Disposing it stops
/// the boards and the gateway.
/// </summary>
public sealed class GatewayRig : IAsyncDisposable
{
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    private readonly CancellationTokenSource _stop = new();
    private readonly List<BoardClient> _boards = new();
    private readonly List<Task> _runs = new();
    private int _hellosPerMinute = 60;
    private int _packetsPerSecond = 200;

    private GatewayRig(Harness h)
    {
        H = h;
    }

    public Harness H { get; }
    public UdpGateway Gateway { get; private set; } = null!;
    public Authed Me { get; private set; } = null!;
    public int Port => Gateway.Port;

    /// <summary>A rig; hellosPerMinute and packetsPerSecond: what one address may send outside a session (BoardsOptions), the clock at the start of one.</summary>
    public static async Task<GatewayRig> Start(int onlineSeconds = 60, int hellosPerMinute = 60, int packetsPerSecond = 200)
    {
        Harness h = new Harness(things: new ThingsOptions { OnlineSeconds = onlineSeconds, ReportEverySeconds = 2 });
        h.Clock.Run();
        GatewayRig rig = new GatewayRig(h) { _hellosPerMinute = hellosPerMinute, _packetsPerSecond = packetsPerSecond };
        (_, string token) = await h.Person();
        rig.Me = await h.Authed(token);
        await rig.StartGateway(0);
        return rig;
    }

    /// <summary>The server started again: a new gateway on the same port, knowing none of the last one's sessions.</summary>
    public async Task RestartGateway()
    {
        int port = Port;
        await Gateway.StopAsync(CancellationToken.None);
        Gateway.Dispose();
        await StartGateway(port);
    }

    private async Task StartGateway(int port)
    {
        BoardParts parts = new BoardParts(H.BoardHello(), new BoardDeclare(H.A), new BoardReport(H.ReportThing()),
                                          new BoardPing(H.ReportThing(), H.Links), new BoardGone(H.A, H.Links), new BoardWiring(H.A),
                                          H.BoardFirmware(), H.Things, H.Frames, Harness.Catalog, H.Live, H.Clock, NullLoggerFactory.Instance);
        BoardsOptions options = new BoardsOptions { Bind = "127.0.0.1", Port = port, PingSeconds = 1, HellosPerMinute = _hellosPerMinute,
                                                         PacketsPerSecond = _packetsPerSecond };
        Gateway = new UdpGateway(parts, Options.Create(options), H.ThingsOptions, H.Live, H.Links, NullLogger<UdpGateway>.Instance);
        await Gateway.StartAsync(CancellationToken.None);
        await Gateway.Listening.Task.WaitAsync(Wait);
    }

    /// <summary>A new controller of the person's, and its setup line pointed at this gateway.</summary>
    public async Task<(ThingWithToken Thing, SetupLine Line)> Enrol(string name = "Kitchen", string chip = "esp32")
    {
        Result<ThingWithToken> r = await H.EnrolThing().Handle(Me, new EnrolRequest(name, chip), H.Caller);
        Assert.True(r.Ok, r.Error?.Code);
        SetupLine line = SetupLine.Parse(r.Value!.SetupLine)! with { Host = "127.0.0.1", Port = Port };
        return (r.Value!, line);
    }

    /// <summary>A board on its own UDP socket, with the usual values (Usual); started unless told not to; screens: the ones its firmware draws itself.</summary>
    public BoardClient Board(SetupLine line, byte mac = 1, uint boot = 1, bool start = true, IReadOnlyList<BoardScreen>? screens = null)
    {
        BoardClient b = new BoardClient(line, BoardSetup.Esp32(mac), new UdpWay(new IPEndPoint(IPAddress.Loopback, Port)), boot, seed: mac)
        {
            Screens = screens ?? Array.Empty<BoardScreen>(),
        };
        Usual(b);
        if (start)
        {
            Start(b);
        }

        return b;
    }

    /// <summary>A DHT's temperature and humidity and a relay's switch, each device with its state.</summary>
    public static void Usual(BoardClient b)
    {
        b.Declare("dht1", "state", ValueKind.Text, false, "", WireValue.OfText("ok"));
        b.Declare("dht1", "temperature", ValueKind.Float, false, "C", WireValue.OfFloat(21.5f));
        b.Declare("dht1", "humidity", ValueKind.Float, false, "%", WireValue.OfFloat(40f));
        b.Declare("relay1", "state", ValueKind.Text, false, "", WireValue.OfText("ok"));
        b.Declare("relay1", "on", ValueKind.Bool, true, "", WireValue.OfBool(false));
    }

    public void Start(BoardClient b)
    {
        _boards.Add(b);
        _runs.Add(b.Run(_stop.Token));
    }

    public async Task<ThingProperty?> Property(Guid thingId, string driver, string name) => await H.Things.Property(thingId, driver, name);

    public IReadOnlyList<ThingLink> LinksOf(Guid thingId) => H.Links.All.Where(l => l.ThingId == thingId).OrderBy(l => l.Began).ToList();

    /// <summary>Until done says yes, or the time is up (false).</summary>
    public static async Task<bool> Until(Func<Task<bool>> done)
    {
        DateTimeOffset end = DateTimeOffset.UtcNow + Wait;
        while (DateTimeOffset.UtcNow < end)
        {
            if (await done())
            {
                return true;
            }

            await Task.Delay(20);
        }

        return await done();
    }

    public static Task<bool> Until(Func<bool> done) => Until(() => Task.FromResult(done()));

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await Task.WhenAny(Task.WhenAll(_runs), Task.Delay(Wait));
        foreach (BoardClient b in _boards)
        {
            await b.DisposeAsync();
        }

        await Gateway.StopAsync(CancellationToken.None);
        Gateway.Dispose();
        _stop.Dispose();
    }
}
