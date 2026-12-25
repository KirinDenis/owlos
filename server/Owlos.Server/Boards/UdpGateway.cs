using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Server.Boards;

/// <summary>
/// The controllers' way in (docs/ARCHITECTURE.md 4, 6): one UDP socket on
/// Boards:Port. The receive loop never waits on the database - it reads the
/// header and hands the packet on: a HELLO to the HELLO worker (one at a
/// time, so two HELLOs of one controller cannot both pass), any other packet
/// to its session's own loop (BoardSession). A tick drives the sessions'
/// clocks; the news (LiveHub) reaches the session of its controller - a wish
/// goes out at once.
/// </summary>
public sealed class UdpGateway : BackgroundService
{
    /// <summary>The smallest packet a controller may ask for: its HELLO's mtu is taken between this and what its way carries.</summary>
    public const int MinMtu = 256;

    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    private readonly BoardParts _parts;
    private readonly BoardsOptions _boards;
    private readonly ThingsOptions _things;
    private readonly LiveHub _live;
    private readonly ILinks _links;
    private readonly ILogger<UdpGateway> _log;
    private readonly AddressMeter _meter;
    // Full: TryWrite says false, and the controller is told ERROR 5 (DropWrite would take the HELLO, drop it and still say true).
    private readonly Channel<HelloItem> _hellos = Channel.CreateBounded<HelloItem>(new BoundedChannelOptions(256)
    {
        FullMode = BoundedChannelFullMode.Wait,
        SingleReader = true,
    });

    private Socket? _socket;
    private CancellationToken _stopping;

    public UdpGateway(BoardParts parts, IOptions<BoardsOptions> boards, IOptions<ThingsOptions> things, LiveHub live, ILinks links, ILogger<UdpGateway> log)
    {
        _parts = parts;
        _boards = boards.Value;
        _things = things.Value;
        _live = live;
        _links = links;
        _log = log;
        _meter = new AddressMeter(_boards.PacketsPerSecond, _boards.HellosPerMinute);
    }

    public SessionTable Table { get; } = new();

    /// <summary>A session without a packet this long is over (Things:OnlineSeconds): the controller is offline.</summary>
    public TimeSpan Silence => _things.Online;

    /// <summary>The port the socket listens on (Boards:Port; when that is 0, the one the system gave); 0 before it listens.</summary>
    public int Port { get; private set; }

    /// <summary>True once the socket listens.</summary>
    public TaskCompletionSource Listening { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_boards.Enabled)
        {
            _log.LogInformation("the UDP gateway is off (Boards:Enabled): controllers report over HTTPS only");
            return;
        }

        _stopping = stoppingToken;
        int ended = await _links.EndAllOpen(LinkEnd.ServerStopped);
        if (ended > 0)
        {
            _log.LogInformation("{Count} links left open when the server last stopped are ended", ended);
        }

        IPAddress bind = IPAddress.Parse(_boards.Bind);
        try
        {
            _socket = new Socket(bind.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            if (bind.Equals(IPAddress.IPv6Any))
            {
                _socket.DualMode = true;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // Windows answers an ICMP "port unreachable" with an error on the NEXT receive (SIO_UDP_CONNRESET): off.
                const int SioUdpConnReset = -1744830452;
                _socket.IOControl(SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
            }

            _socket.Bind(new IPEndPoint(bind, _boards.Port));
        }
        catch (Exception e)
        {
            Listening.TrySetException(e);
            throw;
        }

        Port = ((IPEndPoint)_socket.LocalEndPoint!).Port;
        _log.LogInformation("the UDP gateway listens on {Address}:{Port}", bind, Port);
        Listening.TrySetResult();

        await Task.WhenAll(Receive(stoppingToken), Ticks(stoppingToken), Hellos(stoppingToken), News(stoppingToken));
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<BoardSession> sessions = Table.All;
        foreach (BoardSession s in sessions)
        {
            s.Post(new StopItem(LinkEnd.ServerStopped));
        }

        Task all = Task.WhenAll(sessions.Select(s => s.Loop));
        await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(3), cancellationToken));
        await base.StopAsync(cancellationToken);
        _socket?.Dispose();
    }

    private async Task Receive(CancellationToken stop)
    {
        byte[] buffer = new byte[2048];
        EndPoint any = new IPEndPoint(_socket!.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any, 0);
        while (!stop.IsCancellationRequested)
        {
            SocketReceiveFromResult r;
            try
            {
                r = await _socket.ReceiveFromAsync(buffer, SocketFlags.None, any, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException e)
            {
                _log.LogDebug("UDP receive: {Error}", e.SocketErrorCode);
                continue;
            }

            IPEndPoint from = (IPEndPoint)r.RemoteEndPoint;
            if (r.ReceivedBytes > Packets.MaxPacket)
            {
                continue;
            }

            Dispatch(buffer.AsSpan(0, r.ReceivedBytes).ToArray(), BoardPath.Direct(from));
        }
    }

    /// <summary>
    /// A packet that came this way (straight, or out of a gateway's FORWARD): to the HELLO worker, or to its session.
    /// Only what comes outside a session counts against its address (docs/ARCHITECTURE.md 9) - a HELLO, a packet for
    /// a session that is not there: a session's own packets are for its seal to judge, so a flood from the same
    /// address (a neighbour behind the same router, or a forged one) cannot cut a controller off.
    /// </summary>
    public void Dispatch(byte[] packet, BoardPath path)
    {
        if (!PacketHeader.TryRead(packet, out PacketHeader h))
        {
            return;
        }

        // A child's packets in a FORWARD count against its gateway's address: any session may FORWARD, and HELLOs that way
        // would otherwise pass uncounted - each one a read of the database by the one HELLO worker.
        IPEndPoint? from = path.Address ?? path.Gateway?.Path.Address;
        DateTimeOffset now = _parts.Clock.UtcNow;
        if (h.Type == PacketType.Hello && h.Session == 0 && !h.IsPlain)
        {
            if (from is not null && (!_meter.Packet(from.Address, now) || !_meter.Hello(from.Address, now)))
            {
                return;
            }

            if (!_hellos.Writer.TryWrite(new HelloItem(packet, h, path)))
            {
                SendError(path, ErrorCode.Busy, "busy", packet.Length, HelloPrefix.Of(packet, h)?.BoardNonce);
            }

            return;
        }

        if (h.Session == 0 || h.IsPlain || (path.Gateway is not null && h.Type == PacketType.Forward))
        {
            // Nothing else comes outside a session, a plain packet is never answered, and a FORWARD is not forwarded again.
            return;
        }

        BoardSession? s = Table.ByNumber(h.Session);
        if (s is null)
        {
            if (from is null || _meter.Packet(from.Address, now))
            {
                SendError(path, ErrorCode.NoSession, "", packet.Length);
            }

            return;
        }

        s.Post(new PacketItem(packet, h, path));
    }

    private async Task Hellos(CancellationToken stop)
    {
        try
        {
            await foreach (HelloItem item in _hellos.Reader.ReadAllAsync(stop))
            {
                try
                {
                    await OnHello(item);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _log.LogError(e, "a HELLO failed");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
    }

    private async Task OnHello(HelloItem item)
    {
        HelloPrefix? prefix = HelloPrefix.Of(item.Packet, item.Header);
        if (prefix is null)
        {
            return;
        }

        if (prefix.Version != Packets.Version)
        {
            SendError(item.Path, ErrorCode.Version, "v1", item.Packet.Length, prefix.BoardNonce);
            return;
        }

        (HelloKey? key, ErrorCode error) = await _parts.Hello.Find(prefix.Controller);
        if (key is null)
        {
            SendError(item.Path, error, "", item.Packet.Length, prefix.BoardNonce);
            return;
        }

        byte[]? body;
        using (Sealer helloSeal = new Sealer(KeyDerivation.Hello(key.Secret, prefix.BoardNonce)))
        {
            body = helloSeal.Open(item.Packet, item.Header);
        }

        if (body is null)
        {
            SendError(item.Path, ErrorCode.WrongKey, "wrong key", item.Packet.Length, prefix.BoardNonce);
            return;
        }

        Hello hello;
        try
        {
            hello = Hello.Read(new WireReader(body));
        }
        catch (ProtocolException e)
        {
            _log.LogDebug("controller {Thing}: a HELLO that does not read: {Why}", key.Thing.Id, e.Message);
            return;
        }

        if (Table.Count >= _boards.MaxSessions && Table.ByThing(key.Thing.Id) is null)
        {
            SendError(item.Path, ErrorCode.Busy, "busy", item.Packet.Length, prefix.BoardNonce);
            return;
        }

        HelloTaken? taken = await _parts.Hello.Accept(key.Thing, hello, item.Path.Gateway?.ThingId);
        if (taken is null)
        {
            SendError(item.Path, ErrorCode.OldHello, "", item.Packet.Length, prefix.BoardNonce);
            return;
        }

        DateTimeOffset now = _parts.Clock.UtcNow;
        byte[] serverNonce = RandomNumberGenerator.GetBytes(Packets.NonceSize);
        LinkKeys keys = KeyDerivation.Link(key.Secret, prefix.BoardNonce, serverNonce);
        int mtu = Math.Clamp((int)hello.Mtu, MinMtu, item.Path.MaxPacket);
        BoardSession session = new BoardSession(this, _parts, Table.NewNumber(), taken, keys, item.Path, mtu, now, hello.Built);
        BoardSession? old = Table.Put(session);
        // The HELLO ended the old session's link already.
        old?.Post(new StopItem(null));
        Welcome welcome = new Welcome((ulong)now.ToUnixTimeMilliseconds(), (ushort)_boards.PingSeconds, (ushort)_things.ReportEverySeconds,
                                      (uint)taken.Thing.WiringCrc, taken.DeclareNow);
        session.Welcome(serverNonce, welcome, now);
        session.Start(_stopping);
        _log.LogInformation("controller {Thing} is online ({Chip}, firmware {Firmware}, boot {Boot}, session {Session}{Via}{Draws})",
                            taken.Thing.Id, taken.Thing.Chip, taken.Thing.Firmware, hello.Boot, session.Number,
                            item.Path.Gateway is null ? "" : ", through " + item.Path.Gateway.ThingId,
                            hello.Built.Count == 0 ? "" : ", draws " + string.Join(", ", hello.Built.Select(b => b.Device)) + " itself");
    }

    private async Task Ticks(CancellationToken stop)
    {
        using PeriodicTimer timer = new PeriodicTimer(Tick);
        int n = 0;
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
            {
                DateTimeOffset now = _parts.Clock.UtcNow;
                foreach (BoardSession s in Table.All)
                {
                    s.Post(new TickItem(now));
                }

                if (++n % 100 == 0)
                {
                    _meter.Sweep(now);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
    }

    private async Task News(CancellationToken stop)
    {
        using LiveSubscription news = _live.Subscribe(null);
        try
        {
            await foreach (LiveEvent e in news.Reader.ReadAllAsync(stop))
            {
                if (!ForSessions(e))
                {
                    continue;
                }

                BoardSession? s = Table.ByThing(e.ThingId);
                if (s is not null)
                {
                    s.Post(new LiveItem(e));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
    }

    /// <summary>
    /// The news a session acts on: a wish, a new wiring, a new key, the controller removed or its owner blocked, a new picture
    /// for one of its displays, a firmware sent to it over the air.
    /// </summary>
    private static bool ForSessions(LiveEvent e) =>
        e.Kind == LiveKind.Wish || e.Kind == LiveKind.Wiring || e.Kind == LiveKind.Key || e.Kind == LiveKind.Removed || e.Kind == LiveKind.Refused
        || (e.Kind == LiveKind.Screen && e.Name == LiveScreen.Drawn)
        || (e.Kind == LiveKind.Update && e.Value == UpdateView.StateWord(UpdateState.Waiting));

    /// <summary>A packet to a controller: to its address, or into a FORWARD of its gateway's session.</summary>
    public void SendTo(BoardPath path, byte[] packet)
    {
        if (path.Gateway is { } gateway)
        {
            gateway.Post(new ForwardOutItem(path.Link, path.ChildAddress, packet));
            return;
        }

        try
        {
            _socket?.SendTo(packet, path.Address!);
        }
        catch (SocketException e)
        {
            _log.LogDebug("UDP send to a controller: {Error}", e.SocketErrorCode);
        }
        catch (ObjectDisposedException)
        {
            // the server stops
        }
    }

    /// <summary>
    /// An ERROR outside a session: plain, never larger than the packet it answers. One in answer to a HELLO says
    /// that HELLO's nonce back, or the controller does not believe it (docs/PROTOCOL.md 5).
    /// </summary>
    private void SendError(BoardPath path, ErrorCode code, string text, int answered, byte[]? helloNonce = null) =>
        SendTo(path, ErrorMessage.PlainFor(code, text, answered, helloNonce));
}
