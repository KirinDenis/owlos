using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Owlos.Protocol;

namespace Owlos.FakeBoard;

/// <summary>
/// A controller's side of docs/PROTOCOL.md: HELLO until a WELCOME, then the
/// session - DECLARE when asked, REPORT and PING on their clocks, SET and
/// CONFIG carried out, a wiring, a frame or a built screen's settings taken
/// in by a transfer (a display it draws itself: Screens) - and for such a
/// screen what only the server knows, its values and its histories - a
/// firmware over the air its signer signed (docs/PROTOCOL.md 12), and the
/// packets of its children carried in FORWARDs. One loop (Run) owns the
/// state; the tests and the tool set values from outside (Set) and read what
/// came (the properties). On ERROR 1, 2, 3 and 6 it stops, so a test sees it;
/// a real board waits and tries again, as the protocol's table says.
/// </summary>
public sealed class BoardClient : IAsyncDisposable
{
    /// <summary>A board that got no WELCOME in four HELLOs waits this long more before it tries again.</summary>
    public static readonly TimeSpan HelloPause = TimeSpan.FromSeconds(5);

    /// <summary>"The server is busy" (ERROR 5): the next HELLO this much later.</summary>
    public static readonly TimeSpan BusyPause = TimeSpan.FromSeconds(10);

    /// <summary>Reports at most this often, however often the values change.</summary>
    public static readonly TimeSpan ReportGap = TimeSpan.FromSeconds(1);

    /// <summary>The most bytes of one transfer the board takes (a 480x320 frame, raw, is 307,200); a firmware goes to its slot (FirmwareSlot).</summary>
    public const int MaxTransfer = 320 * 1024;

    /// <summary>A firmware kept: it restarts into it this much later, so a DONE sent again gets its answer too (firmware/components/owl_proto).</summary>
    public static readonly TimeSpan FirmwareRestart = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(20);

    private readonly Guid _id;
    private readonly byte[] _secret;
    private readonly BoardSetup _setup;
    private readonly IBoardWay _way;
    private readonly Channel<BoardItem> _inbox = Channel.CreateBounded<BoardItem>(new BoundedChannelOptions(1024)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    private readonly ConcurrentDictionary<string, BoardClient> _children = new();
    private readonly object _lock = new();
    private readonly List<BoardValue> _values = new();
    private readonly Queue<(PacketType Type, byte[] Body, object? Note)> _queue = new();
    private readonly Outbox _outbox = new();
    private readonly Dictionary<byte, (uint Crc, byte[] Bytes)> _frames = new();
    // The settings each built screen runs, by its display's id (kept across a wiring, as a firmware keeps
    // them), and which of its displays, by their numbers, draw themselves now.
    private readonly Dictionary<string, (uint Crc, byte[] Bytes)> _settings = new();
    private readonly HashSet<byte> _itself = new();
    // What the server sent a display that draws itself of what only it knows (docs/PROTOCOL.md 8.2, 8.3), by the display's id, as its
    // settings: a new wiring keeps them.
    private readonly Dictionary<string, byte[]> _screenValues = new();
    private readonly Dictionary<string, byte[]> _screenHistories = new();
    private IReadOnlyList<BoardScreen> _screens = Array.Empty<BoardScreen>();
    private readonly DateTimeOffset _born = DateTimeOffset.UtcNow;
    private readonly Random _loseOut;
    private readonly Random _loseIn;

    private bool _changed;
    private bool _declareAgain;
    private byte[] _boardNonce = Array.Empty<byte>();
    private uint _helloDeclaration;
    private uint _hello;
    private int _helloSends;
    private DateTimeOffset _helloDue;
    private ushort _session;
    private Sealer? _seal;
    private Sealer? _open;
    private ReplayWindow _replay = new();
    private uint _seq;
    private bool _declared;
    private DateTimeOffset _nextPing;
    private DateTimeOffset _nextReport;
    private DateTimeOffset _lastReport;
    private TimeSpan _ping = TimeSpan.FromSeconds(20);
    private TimeSpan _report = TimeSpan.FromSeconds(10);
    private TransferReceiver? _receiving;
    private (byte Transfer, DoneResult Result)? _lastDone;
    // A firmware over the air, kept: the version its header names, and when it restarts into it.
    private string _newFirmware = "";
    private DateTimeOffset? _restartAt;

    public BoardClient(SetupLine line, BoardSetup setup, IBoardWay way, uint boot = 1, int seed = 1)
    {
        _id = line.Id;
        _secret = SetupLine.SecretBytes(line.Secret) ?? throw new ArgumentException("The setup line's secret does not read.", nameof(line));
        _setup = setup;
        _way = way;
        Boot = boot;
        _loseOut = new Random(seed);
        _loseIn = new Random(seed + 1);
        Firmware = setup.Firmware;
    }

    public Guid Id => _id;
    public BoardStage Stage { get; private set; } = BoardStage.Hello;
    public uint Boot { get; private set; }

    /// <summary>Why it last started, as ESP-IDF's esp_reset_reason_t: 1 power on, 3 software.</summary>
    public byte Reset { get; set; } = 1;

    public ushort Session => _session;
    public int Welcomes { get; private set; }
    public Welcome? LastWelcome { get; private set; }
    public ErrorCode? LastError { get; private set; }
    public int Declares { get; private set; }
    public int Reports { get; private set; }
    public int Pings { get; private set; }

    /// <summary>The server's clock, as its last PING's ACK said it; null: none said it yet.</summary>
    public DateTimeOffset? ServerClock { get; private set; }
    public int WishesTaken { get; private set; }
    public int Restarts { get; private set; }
    public int Sent { get; private set; }
    public int Retries { get; private set; }

    /// <summary>The wiring it runs (its bytes, as the transfer brought them); null: none yet.</summary>
    public byte[]? WiringBytes { get; private set; }

    /// <summary>The CRC32 of the wiring it runs, as its HELLO says it; 0: none (an empty wiring is none too).</summary>
    public uint WiringCrc { get; private set; }

    public IReadOnlyList<WiredDevice> Devices { get; private set; } = Array.Empty<WiredDevice>();
    public int WiringsTaken { get; private set; }
    public int FramesTaken { get; private set; }
    public int ScreensTaken { get; private set; }
    public int ValuesTaken { get; private set; }
    public int HistoriesTaken { get; private set; }

    /// <summary>The firmware it runs, as its HELLO says it: its setup's, until one comes over the air.</summary>
    public string Firmware { get; private set; }

    /// <summary>
    /// Whose firmware it takes over the air (docs/PROTOCOL.md 12): a signer's 16 bytes, as a board is given them over USB, which its
    /// HELLO says. Null: it takes none, and its HELLO says nothing of it, as a firmware before them.
    /// </summary>
    public byte[]? Signer { get; set; }

    /// <summary>The bytes of the app slot it does not run from: a bigger firmware is refused at its START.</summary>
    public int FirmwareSlot { get; set; } = 0x1E0000;

    /// <summary>As a firmware that does not reach its server would: after the restart into one that came over the air, it comes back with the one it had.</summary>
    public bool GoesBack { get; set; }

    /// <summary>Its check of a firmware's signature fails, whatever came: the server hears DONE 3, as from a board whose signer it is not.</summary>
    public bool SignatureFails { get; set; }

    /// <summary>The firmware that came over the air, whole and its signature held; null: none came.</summary>
    public byte[]? FirmwareBytes { get; private set; }

    public int FirmwaresTaken { get; private set; }

    /// <summary>The screens its firmware was built with: set before it starts, or by a new firmware (Flashed). Its HELLO names them.</summary>
    public IReadOnlyList<BoardScreen> Screens { get => _screens; init => _screens = value; }

    /// <summary>The WiFi signal its PINGs say (dBm), and its address on the network.</summary>
    public sbyte Rssi { get; set; } = -61;
    public byte[] Ip { get; set; } = new byte[] { 192, 168, 1, 50 };

    /// <summary>The share of the board's packets lost on the way out (0..1), to make the retries work.</summary>
    public double LossOut { get; set; }

    /// <summary>The share of the server's packets lost on the way in (0..1).</summary>
    public double LossIn { get; set; }

    /// <summary>When a wiring is kept: the values its devices have (a real board's drivers say them); null keeps the values as they are.</summary>
    public Func<IReadOnlyList<WiredDevice>, IReadOnlyList<BoardValue>>? ValuesOf { get; set; }

    /// <summary>Something happened, in a word, for the tool to print.</summary>
    public event Action<string>? Said;

    private int Mtu => Math.Min(_setup.Mtu, _way.MaxPacket);
    private int MaxBody => Mtu - Packets.HeaderSize - Packets.TagSize;

    /// <summary>A value the board has; declared again in a session when the board has declared already.</summary>
    public void Declare(string device, string name, ValueKind kind, bool writable, string unit, WireValue initial)
    {
        lock (_lock)
        {
            _values.Add(new BoardValue(new DeclaredValue(device, name, kind, writable, unit), initial));
            _declareAgain = true;
            _changed = true;
        }
    }

    /// <summary>A value now, as a sensor would give it: reported soon (at most once a second).</summary>
    public void Set(string device, string name, WireValue value)
    {
        lock (_lock)
        {
            int i = _values.FindIndex(v => v.Declared.Device == device && v.Declared.Name == name);
            if (i < 0)
            {
                throw new ArgumentException($"{device}.{name} is not declared.");
            }

            _values[i] = _values[i] with { Value = value };
            _changed = true;
        }
    }

    /// <summary>The values the board has now, as it declares them.</summary>
    public IReadOnlyList<DeclaredValue> Declared()
    {
        lock (_lock)
        {
            return _values.Select(v => v.Declared).ToList();
        }
    }

    public WireValue? Get(string device, string name)
    {
        lock (_lock)
        {
            BoardValue? v = _values.FirstOrDefault(v => v.Declared.Device == device && v.Declared.Name == name);
            return v?.Value;
        }
    }

    /// <summary>The frame a display shows, by the display's number in the wiring; null: none yet, or it draws itself.</summary>
    public (uint Crc, byte[] Bytes)? FrameOf(byte device)
    {
        lock (_lock)
        {
            return !_itself.Contains(device) && _frames.TryGetValue(device, out (uint Crc, byte[] Bytes) f) ? f : null;
        }
    }

    /// <summary>The settings a display it draws itself runs, by the display's number; null: the server draws it.</summary>
    public (uint Crc, byte[] Bytes)? SettingsOf(byte device)
    {
        lock (_lock)
        {
            return _itself.Contains(device) && device < Devices.Count && _settings.TryGetValue(Devices[device].Id, out (uint Crc, byte[] Bytes) s) ? s : null;
        }
    }

    /// <summary>The other controllers' values the server sent a display it draws itself (docs/PROTOCOL.md 8.2); null: none.</summary>
    public byte[]? ScreenValuesOf(byte device)
    {
        lock (_lock)
        {
            return device < Devices.Count && _screenValues.TryGetValue(Devices[device].Id, out byte[]? v) ? v : null;
        }
    }

    /// <summary>The histories the server sent a display it draws itself (docs/PROTOCOL.md 8.3); null: none.</summary>
    public byte[]? ScreenHistoriesOf(byte device)
    {
        lock (_lock)
        {
            return device < Devices.Count && _screenHistories.TryGetValue(Devices[device].Id, out byte[]? h) ? h : null;
        }
    }

    /// <summary>A child board on this one's ESP-NOW, by its MAC: its packets go out in this board's session.</summary>
    public BoardClient Child(SetupLine line, BoardSetup setup, uint boot = 1) => new(line, setup, new ChildWay(this, setup.Mac), boot);

    public void Leave() => _inbox.Writer.TryWrite(new LeaveItem());

    public void Restart() => _inbox.Writer.TryWrite(new RestartItem());

    /// <summary>A new firmware written to it, built with these screens: it starts again, its wiring kept, and draws them itself.</summary>
    public void Flashed(IReadOnlyList<BoardScreen> screens) => _inbox.Writer.TryWrite(new FlashedItem(screens));

    /// <summary>Until done says yes, or the time is up (false).</summary>
    public async Task<bool> Until(Func<BoardClient, bool> done, TimeSpan timeout)
    {
        DateTimeOffset end = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < end)
        {
            if (done(this))
            {
                return true;
            }

            await Task.Delay(Step);
        }

        return done(this);
    }

    public async Task Run(CancellationToken stop)
    {
        _way.Start(this, stop);
        StartHello(DateTimeOffset.UtcNow);
        while (!stop.IsCancellationRequested && Stage != BoardStage.Stopped)
        {
            BoardItem? item = await Next(stop);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            switch (item)
            {
                case InPacket p:
                    OnPacket(p.Packet, now);
                    break;
                case OutForward f:
                    if (Stage == BoardStage.Session)
                    {
                        Send(PacketType.Forward, Body(new ForwardMessage(ForwardLink.EspNow, f.Address, f.Packet).Write), PacketFlags.None);
                    }

                    break;
                case LeaveItem:
                    if (Stage == BoardStage.Session)
                    {
                        Send(PacketType.Ping, Body(PingNow(now).Write), PacketFlags.Bye);
                    }

                    Stage = BoardStage.Stopped;
                    Said?.Invoke("bye");
                    return;
                case FlashedItem f:
                    _screens = f.Screens;
                    Restarted(now);
                    break;
                case RestartItem:
                    Restarted(now);
                    break;
            }

            Tick(now);
        }
    }

    /// <summary>A packet for the board, from its way.</summary>
    public void Deliver(byte[] packet)
    {
        bool lost;
        lock (_loseIn)
        {
            lost = LossIn > 0 && _loseIn.NextDouble() < LossIn;
        }

        if (!lost)
        {
            _inbox.Writer.TryWrite(new InPacket(packet));
        }
    }

    /// <summary>A child's packet, to go out in this board's session.</summary>
    public void ForwardOut(byte[] address, byte[] packet) => _inbox.Writer.TryWrite(new OutForward(address, packet));

    public void Adopt(byte[] address, BoardClient child) => _children[Convert.ToHexString(address)] = child;

    private async Task<BoardItem?> Next(CancellationToken stop)
    {
        if (_inbox.Reader.TryRead(out BoardItem? ready))
        {
            return ready;
        }

        using CancellationTokenSource wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wait.CancelAfter(Step);
        try
        {
            if (await _inbox.Reader.WaitToReadAsync(wait.Token) && _inbox.Reader.TryRead(out BoardItem? item))
            {
                return item;
            }
        }
        catch (OperationCanceledException)
        {
            // the step is over, or the board stops
        }

        return null;
    }

    private void StartHello(DateTimeOffset now)
    {
        Stage = BoardStage.Hello;
        _session = 0;
        _seal?.Dispose();
        _open?.Dispose();
        _seal = null;
        _open = null;
        _outbox.Clear();
        _queue.Clear();
        _receiving = null;
        _lastDone = null;
        _declared = false;
        _helloSends = 0;
        _helloDue = now;
    }

    private void Restarted(DateTimeOffset now)
    {
        DrawItself(Devices);                     // it runs the wiring it kept, its built screens' displays drawing themselves
        Boot++;
        _hello = 0;
        Reset = 3;
        Restarts++;
        Said?.Invoke("restart");
        StartHello(now);
    }

    private void Tick(DateTimeOffset now)
    {
        if (_restartAt is { } at && now >= at)
        {
            _restartAt = null;
            if (!GoesBack)
            {
                Firmware = _newFirmware;
            }

            Said?.Invoke(GoesBack ? $"the new firmware did not reach its server: back to {Firmware}" : $"restarted into firmware {Firmware}, on trial");
            Restarted(now);
            return;
        }

        if (Stage == BoardStage.Hello)
        {
            if (now >= _helloDue)
            {
                SendHello(now);
            }

            return;
        }

        if (Stage != BoardStage.Session)
        {
            return;
        }

        if (_outbox.Lost(now))
        {
            // Four sends and no ACK: the way to the server is gone - HELLO again.
            Said?.Invoke("lost the server");
            StartHello(now);
            return;
        }

        if (_outbox.DueAgain(now))
        {
            Retries++;
            SendMessage(now);
        }

        if (_outbox.Busy)
        {
            return;
        }

        if (_queue.Count > 0)
        {
            (PacketType type, byte[] body, object? note) = _queue.Dequeue();
            _outbox.Put(type, body, note);
            SendMessage(now);
            return;
        }

        bool again;
        lock (_lock)
        {
            again = _declareAgain && _declared;
        }

        if (again)
        {
            QueueDeclare();
            return;
        }

        if (!_declared)
        {
            return;
        }

        if (now >= _nextPing)
        {
            _outbox.Put(PacketType.Ping, Body(PingNow(now).Write));
            SendMessage(now);
            _nextPing = now + _ping;
            return;
        }

        bool changed;
        lock (_lock)
        {
            changed = _changed;
        }

        if ((changed && now - _lastReport >= ReportGap) || now >= _nextReport)
        {
            SendReport(now);
        }
    }

    private void SendHello(DateTimeOffset now)
    {
        _boardNonce = RandomNumberGenerator.GetBytes(Packets.NonceSize);
        _hello++;
        _helloDeclaration = DeclarationCrc();
        Hello h = new Hello(Boot, _hello, _setup.Chip, Firmware, _setup.Board, _setup.Mac, Reset, WiringCrc, _helloDeclaration, (ushort)Mtu,
                            Screens.Select(s => new BuiltScreen(s.Device, s.Key)).ToList(), Signer);
        byte[] prefix = new HelloPrefix(Packets.Version, _id, _boardNonce).ToBytes();
        using (Sealer s = new Sealer(KeyDerivation.Hello(_secret, _boardNonce)))
        {
            SendPacket(s.Seal(PacketType.Hello, 0, 0, PacketFlags.None, prefix, Body(h.Write)));
        }

        _helloSends++;
        if (_helloSends < Packets.MessageWaits.Length)
        {
            _helloDue = now + Packets.MessageWaits[_helloSends - 1];
        }
        else
        {
            _helloDue = now + Packets.MessageWaits[^1] + HelloPause;
            _helloSends = 0;
        }
    }

    private void OnPacket(byte[] packet, DateTimeOffset now)
    {
        if (!PacketHeader.TryRead(packet, out PacketHeader h))
        {
            return;
        }

        if (h.IsPlain)
        {
            if (h.Type == PacketType.Error && h.Session == 0)
            {
                try
                {
                    // As the firmware: "no such session" as it is; any other only in answer to its last HELLO,
                    // whose nonce it says back (docs/PROTOCOL.md 5).
                    WireReader r = new WireReader(PlainPacket.Body(packet, h));
                    ErrorMessage e = ErrorMessage.Read(r);
                    byte[]? nonce = ErrorMessage.NonceOf(r);
                    bool ours = Stage == BoardStage.Hello && nonce is not null && nonce.AsSpan().SequenceEqual(_boardNonce);
                    if (e.Code == ErrorCode.NoSession || ours)
                    {
                        OnError(e, now);
                    }
                }
                catch (ProtocolException)
                {
                    // not an ERROR that reads
                }
            }

            return;
        }

        if (h.Type == PacketType.Welcome)
        {
            if (Stage == BoardStage.Hello)
            {
                OnWelcome(packet, h, now);
            }

            return;
        }

        if (Stage != BoardStage.Session || h.Session != _session)
        {
            return;
        }

        byte[]? body = _open!.Open(packet, h);
        if (body is null || !_replay.Fresh(h.Seq))
        {
            return;
        }

        _replay.Mark(h.Seq);
        try
        {
            WireReader r = new WireReader(body);
            switch (h.Type)
            {
                case PacketType.Ack:
                    OnAck(Ack.Read(r));
                    break;
                case PacketType.Set:
                    Take(ValueList.Read(r, KindOf));
                    SendAck(Ack.Of(h.Seq));
                    break;
                case PacketType.Config:
                    OnConfig(h, ConfigMessage.Read(r), now);
                    break;
                case PacketType.Start:
                    OnStart(h, StartMessage.Read(r));
                    break;
                case PacketType.Data:
                    OnData(h, DataMessage.Read(r));
                    break;
                case PacketType.Done:
                    OnDone(h, DoneMessage.Read(r));
                    break;
                case PacketType.Error:
                    OnError(ErrorMessage.Read(r), now);
                    break;
                case PacketType.Forward:
                    ForwardMessage f = ForwardMessage.Read(r);
                    if (_children.TryGetValue(Convert.ToHexString(f.Address), out BoardClient? child))
                    {
                        child.Deliver(f.Inner);
                    }

                    break;
            }
        }
        catch (ProtocolException)
        {
            // a body that does not read is dropped, as a lost packet
        }
    }

    private void OnWelcome(byte[] packet, PacketHeader h, DateTimeOffset now)
    {
        if (h.Session == 0 || packet.Length < Packets.HeaderSize + Packets.WelcomePrefixSize)
        {
            return;
        }

        byte[] serverNonce = packet.AsSpan(Packets.HeaderSize, Packets.WelcomePrefixSize).ToArray();
        LinkKeys keys = KeyDerivation.Link(_secret, _boardNonce, serverNonce);
        Sealer open = new Sealer(keys.ServerToBoard);
        byte[]? body = open.Open(packet, h);
        Welcome w;
        try
        {
            // Null: a WELCOME to an earlier HELLO (another nonce) - the answer to the last one comes.
            w = body is null ? throw new ProtocolException("not for this HELLO") : Welcome.Read(new WireReader(body));
        }
        catch (ProtocolException)
        {
            open.Dispose();
            return;
        }

        _open = open;
        _seal = new Sealer(keys.BoardToServer);
        _session = h.Session;
        _replay = new ReplayWindow();
        _replay.Mark(h.Seq);
        _seq = 0;
        Stage = BoardStage.Session;
        Welcomes++;
        LastWelcome = w;
        LastError = null;
        if (w.PingSeconds > 0)
        {
            _ping = TimeSpan.FromSeconds(w.PingSeconds);
        }

        if (w.ReportSeconds > 0)
        {
            _report = TimeSpan.FromSeconds(w.ReportSeconds);
        }

        _nextPing = now + _ping;
        _nextReport = now;
        _lastReport = DateTimeOffset.MinValue;
        _declared = !w.Declare;
        lock (_lock)
        {
            _changed = true;
            // A value declared after the HELLO went is declared now, in the session.
            _declareAgain = !w.Declare && DeclarationCrc() != _helloDeclaration;
        }

        if (w.Declare)
        {
            QueueDeclare();
        }

        Said?.Invoke($"welcome: session {h.Session}, ping {_ping.TotalSeconds} s, report {_report.TotalSeconds} s" +
                     (w.Declare ? ", declare" : "") + (w.Wiring != WiringCrc ? ", a new wiring follows" : ""));
    }

    private void QueueDeclare()
    {
        List<DeclaredValue> values;
        lock (_lock)
        {
            values = _values.Select(v => v.Declared).ToList();
            _declareAgain = false;
        }

        IReadOnlyList<DeclarePart> parts = Declaration.Split(values, MaxBody);
        for (int i = 0; i < parts.Count; i++)
        {
            _queue.Enqueue((PacketType.Declare, Body(parts[i].Write), i == parts.Count - 1 ? "declared" : null));
        }

        _declared = false;
    }

    private void OnAck(Ack ack)
    {
        if (!_outbox.Busy)
        {
            return;
        }

        PacketType type = _outbox.Type!.Value;
        object? note = _outbox.Note;
        if (!_outbox.Acked(ack.Acked))
        {
            return;
        }

        switch (type)
        {
            case PacketType.Declare:
                if (note is "declared")
                {
                    _declared = true;
                    Declares++;
                    lock (_lock)
                    {
                        _changed = true;
                    }
                }

                break;
            case PacketType.Report:
                Reports++;
                if (ack.More.Length > 0)
                {
                    Take(ValueList.Read(ack.ReadMore(), KindOf));
                }

                break;
            case PacketType.Ping:
                Pings++;
                if (ack.More.Length >= 8)
                {
                    ServerClock = DateTimeOffset.FromUnixTimeMilliseconds((long)ack.ReadMore().U64());
                }

                break;
        }
    }

    /// <summary>Wishes carried out: a writable value set, and reported back.</summary>
    private void Take(ValueList wishes)
    {
        lock (_lock)
        {
            foreach (ValueEntry e in wishes.Entries)
            {
                if (e.Number < _values.Count && _values[e.Number].Declared.Writable)
                {
                    _values[e.Number] = _values[e.Number] with { Value = e.Value };
                    _changed = true;
                    WishesTaken++;
                    Said?.Invoke($"wish: {_values[e.Number].Declared.Device}.{_values[e.Number].Declared.Name} = {e.Value.ToInvariant()}");
                }
            }
        }
    }

    private void OnConfig(PacketHeader h, ConfigMessage c, DateTimeOffset now)
    {
        SendAck(Ack.Of(h.Seq));
        if (c.PingSeconds > 0)
        {
            _ping = TimeSpan.FromSeconds(c.PingSeconds);
        }

        if (c.ReportSeconds > 0)
        {
            _report = TimeSpan.FromSeconds(c.ReportSeconds);
        }

        if ((h.Flags & PacketFlags.Restart) != 0)
        {
            Restarted(now);
        }
    }

    private void OnStart(PacketHeader h, StartMessage s)
    {
        StartStatus status;
        if (s.Kind == TransferKind.Wiring && WiringBytes is not null && Crc32.Of(WiringBytes) == s.Crc)
        {
            status = StartStatus.Have;
        }
        else if (s.Kind == TransferKind.Frame && FrameOf(s.Device) is { } shown && shown.Crc == s.Crc)
        {
            status = StartStatus.Have;
        }
        else if (s.Kind == TransferKind.Screen && SettingsOf(s.Device) is { } runs && runs.Crc == s.Crc)
        {
            status = StartStatus.Have;
        }
        else if (s.Kind == TransferKind.Screen && ScreenFor(s.Device) is null)
        {
            status = StartStatus.TooBig;           // a display its firmware has no screen for
        }
        else if (s.Kind is TransferKind.Values or TransferKind.Histories && SettingsOf(s.Device) is null)
        {
            status = StartStatus.TooBig;           // a display it does not draw itself
        }
        else if (s.Kind == TransferKind.Firmware && !TakesFirmware(s))
        {
            status = StartStatus.TooBig;           // no signer, another key's firmware, or bigger than its slot
        }
        else if (s.Kind != TransferKind.Firmware && s.Size > MaxTransfer)
        {
            status = StartStatus.TooBig;
        }
        else
        {
            // A START again (its ACK was lost) begins the same transfer again: no DATA came before its ACK.
            _receiving = new TransferReceiver(s);
            status = StartStatus.Send;
        }

        _lastDone = null;
        SendAck(Ack.Status(h.Seq, status));
    }

    private void OnData(PacketHeader h, DataMessage d)
    {
        if (_receiving is null || d.Transfer != _receiving.Start.Transfer)
        {
            return;
        }

        ushort next = _receiving.Take(d);
        SendAck(Ack.Chunk(h.Seq, d.Transfer, next));
    }

    private void OnDone(PacketHeader h, DoneMessage d)
    {
        DoneResult result;
        if (_lastDone is { } done && done.Transfer == d.Transfer)
        {
            // The DONE sent again: its ACK was lost - the same answer.
            result = done.Result;
        }
        else if (_receiving is null || _receiving.Start.Transfer != d.Transfer)
        {
            result = DoneResult.CrcMismatch;
        }
        else
        {
            result = _receiving.Finish(out byte[] bytes);
            if (result == DoneResult.Kept)
            {
                result = Keep(_receiving.Start, bytes);
            }

            _lastDone = (d.Transfer, result);
            _receiving = null;
        }

        SendAck(Ack.Result(h.Seq, result));
    }

    /// <summary>Whether it takes this firmware: it has a signer, the START's key is its signer's, and its slot holds it.</summary>
    private bool TakesFirmware(StartMessage s)
    {
        if (Signer is null || Signer.All(b => b == 0) || s.Key is null || s.Size > FirmwareSlot)
        {
            return false;
        }

        return SHA256.HashData(s.Key).AsSpan(0, Hello.SignerBytes).SequenceEqual(Signer);
    }

    /// <summary>Whether a firmware's signature holds on this controller under this key: over FirmwareSignature.Digest (docs/PROTOCOL.md 12).</summary>
    public static bool Holds(byte[] key, Guid controller, byte[] bytes, byte[] signature) =>
        HoldsOver(key, FirmwareSignature.Digest(controller, bytes), signature);

    /// <summary>Whether the signature holds for this SHA-256 under this key: ECDSA P-256.</summary>
    public static bool HoldsOver(byte[] key, byte[] digest, byte[] signature)
    {
        try
        {
            using ECDsa e = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = key[1..33], Y = key[33..65] },
            });
            return e.VerifyHash(digest, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;                          // not a point of the curve
        }
    }

    /// <summary>
    /// An app image as far as a board here reads one: ESP-IDF's magic at its start, its version where esp_app_desc_t has it (its
    /// magic at 32, the version at 48), the rest of its size made up.
    /// </summary>
    public static byte[] Image(string version, int size)
    {
        byte[] b = new byte[size];
        for (int i = 80; i < size; i++)
        {
            b[i] = (byte)(i * 31 + 7);
        }

        b[0] = 0xE9;
        BitConverter.GetBytes(0xABCD5432u).CopyTo(b, 32);
        Encoding.ASCII.GetBytes(version).CopyTo(b, 48);
        return b;
    }

    /// <summary>The version an app image names (Image); null when it is not one.</summary>
    public static string? ImageVersion(byte[] image)
    {
        if (image.Length < 80 || image[0] != 0xE9 || BitConverter.ToUInt32(image, 32) != 0xABCD5432u)
        {
            return null;
        }

        string version = Encoding.ASCII.GetString(image, 48, 32).Split('\0')[0];
        return version.Length > 0 ? version : null;
    }

    private DoneResult Keep(StartMessage start, byte[] bytes)
    {
        if (start.Kind == TransferKind.Firmware)
        {
            if (SignatureFails || !Holds(start.Key!, _id, bytes, start.Signature!))
            {
                Said?.Invoke("a firmware whose signature does not hold: not taken");
                return DoneResult.Unsigned;
            }

            if (ImageVersion(bytes) is not { } version)
            {
                return DoneResult.Unusable;        // not an app a board runs
            }

            if (FirmwareSignature.Older(version, Firmware))
            {
                Said?.Invoke($"a firmware older than the one it runs ({version}, it runs {Firmware}): not taken");
                return DoneResult.Older;
            }

            FirmwareBytes = bytes;
            FirmwaresTaken++;
            _newFirmware = version;
            _restartAt = DateTimeOffset.UtcNow + FirmwareRestart;
            Said?.Invoke($"firmware over the air: {bytes.Length} bytes, {version}");
            return DoneResult.Kept;
        }

        if (start.Kind == TransferKind.Frame)
        {
            lock (_lock)
            {
                _frames[start.Device] = (start.Crc, bytes);
                _itself.Remove(start.Device);      // the server draws it from now on
                if (start.Device < Devices.Count)
                {
                    _screenValues.Remove(Devices[start.Device].Id);
                    _screenHistories.Remove(Devices[start.Device].Id);
                }
            }

            FramesTaken++;
            Said?.Invoke($"frame for display {start.Device}: {bytes.Length} bytes");
            return DoneResult.Kept;
        }

        if (start.Kind == TransferKind.Screen)
        {
            // Its settings are its layout's: the key they name is the one built in, the count of tiles its.
            BoardScreen? screen = ScreenFor(start.Device);
            if (screen is null || bytes.Length < 5 || BitConverter.ToUInt32(bytes, 1) != screen.Key)
            {
                return DoneResult.Unusable;
            }

            lock (_lock)
            {
                _settings[screen.Device] = (start.Crc, bytes);
                _itself.Add(start.Device);
                _screenValues.Remove(screen.Device);   // new settings: what came for the old ones is gone
                _screenHistories.Remove(screen.Device);
            }

            ScreensTaken++;
            Said?.Invoke($"screen settings for display {start.Device}: {bytes.Length} bytes");
            return DoneResult.Kept;
        }

        if (start.Kind is TransferKind.Values or TransferKind.Histories)
        {
            // They go with the settings it runs: the CRC they name is theirs.
            if (SettingsOf(start.Device) is not { } runs || bytes.Length < 5 || BitConverter.ToUInt32(bytes, 1) != runs.Crc)
            {
                return DoneResult.Unusable;
            }

            bool values = start.Kind == TransferKind.Values;
            lock (_lock)
            {
                (values ? _screenValues : _screenHistories)[Devices[start.Device].Id] = bytes;
            }

            if (values)
            {
                ValuesTaken++;
            }
            else
            {
                HistoriesTaken++;
            }

            Said?.Invoke($"screen {(values ? "values" : "histories")} for display {start.Device}: {bytes.Length} bytes");
            return DoneResult.Kept;
        }

        if (start.Kind != TransferKind.Wiring)
        {
            return DoneResult.Unusable;
        }

        IReadOnlyList<WiredDevice> devices;
        try
        {
            devices = Wiring.Decode(bytes);
        }
        catch (ProtocolException)
        {
            return DoneResult.Unusable;
        }

        WiringBytes = bytes;
        WiringCrc = devices.Count == 0 ? 0 : start.Crc;
        Devices = devices;
        WiringsTaken++;
        DrawItself(devices);

        Said?.Invoke($"wiring kept: {devices.Count} devices ({string.Join(", ", devices.Select(d => d.Id + " " + d.Driver))})");
        if (ValuesOf is not null)
        {
            // The new devices run: their values are new, and declared again.
            IReadOnlyList<BoardValue> values = ValuesOf(devices);
            lock (_lock)
            {
                _values.Clear();
                _values.AddRange(values);
                _declareAgain = true;
                _changed = true;
            }
        }

        return DoneResult.Kept;
    }

    /// <summary>The displays of the wiring it runs that its built screens are: each draws itself again, from the settings it holds.</summary>
    private void DrawItself(IReadOnlyList<WiredDevice> devices)
    {
        lock (_lock)
        {
            _itself.Clear();
            foreach (BoardScreen s in Screens)
            {
                int place = devices.ToList().FindIndex(d => d.Id == s.Device);
                if (place >= 0)
                {
                    // the settings it holds, when they are this layout's (a new firmware may hold another's): else the build's own
                    bool held = _settings.TryGetValue(s.Device, out (uint Crc, byte[] Bytes) kept)
                        && kept.Bytes.Length >= 5 && BitConverter.ToUInt32(kept.Bytes, 1) == s.Key;
                    if (!held)
                    {
                        _settings[s.Device] = (Crc32.Of(s.Settings), s.Settings);
                    }

                    _itself.Add((byte)place);
                }
            }
        }
    }

    /// <summary>The built screen of a display, by its number in the wiring it runs; null: none.</summary>
    private BoardScreen? ScreenFor(byte device)
    {
        IReadOnlyList<WiredDevice> devices = Devices;
        return device < devices.Count ? Screens.FirstOrDefault(s => s.Device == devices[device].Id) : null;
    }

    private void OnError(ErrorMessage e, DateTimeOffset now)
    {
        LastError = e.Code;
        Said?.Invoke($"error {(int)e.Code} {e.Code}" + (e.Text.Length > 0 ? ": " + e.Text : ""));
        switch (e.Code)
        {
            case ErrorCode.OldHello:
                // Its count was on already: say HELLO again, now.
                if (Stage == BoardStage.Hello)
                {
                    _helloDue = now;
                }

                break;
            case ErrorCode.NoSession:
                StartHello(now);
                break;
            case ErrorCode.Busy:
                StartHello(now);
                _helloDue = now + BusyPause;
                break;
            case ErrorCode.TransferFailed:
                _receiving = null;
                break;
            default:
                Stage = BoardStage.Stopped;
                break;
        }
    }

    private void SendReport(DateTimeOffset now)
    {
        List<ValueEntry> entries = new List<ValueEntry>();
        lock (_lock)
        {
            for (int i = 0; i < _values.Count; i++)
            {
                entries.Add(new ValueEntry((byte)i, _values[i].Value));
            }

            _changed = false;
        }

        IReadOnlyList<ValueList> lists = ValueList.Split(entries, MaxBody);
        _outbox.Put(PacketType.Report, Body(lists[0].Write));
        SendMessage(now);
        for (int i = 1; i < lists.Count; i++)
        {
            _queue.Enqueue((PacketType.Report, Body(lists[i].Write), null));
        }

        _lastReport = now;
        _nextReport = now + _report;
    }

    private Ping PingNow(DateTimeOffset now)
    {
        List<FrameShown> frames = new List<FrameShown>();
        lock (_lock)
        {
            foreach (KeyValuePair<byte, (uint Crc, byte[] Bytes)> f in _frames)
            {
                if (!_itself.Contains(f.Key))
                {
                    frames.Add(new FrameShown(f.Key, f.Value.Crc));
                }
            }

            foreach (byte d in _itself)
            {
                frames.Add(new FrameShown(d, _settings[Devices[d].Id].Crc));
            }
        }

        uint uptime = (uint)(now - _born).TotalSeconds;
        return new Ping(uptime, 182_000, 151_000, Rssi, 6, Ip, "fakenet",
                        new byte[] { 0x02, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE }, 452, frames);
    }

    private void SendMessage(DateTimeOffset now)
    {
        PacketFlags flags = _outbox.Flags | (_outbox.Sends > 0 ? PacketFlags.Retry : PacketFlags.None);
        uint seq = Send(_outbox.Type!.Value, _outbox.Body, flags);
        _outbox.Sent(seq, now);
    }

    private void SendAck(Ack ack) => Send(PacketType.Ack, Body(ack.Write), PacketFlags.None);

    private uint Send(PacketType type, byte[] body, PacketFlags flags)
    {
        uint seq = ++_seq;
        SendPacket(_seal!.Seal(type, _session, seq, flags, ReadOnlySpan<byte>.Empty, body));
        return seq;
    }

    private void SendPacket(byte[] packet)
    {
        Sent++;
        if (LossOut > 0 && _loseOut.NextDouble() < LossOut)
        {
            return;
        }

        _way.Send(packet);
    }

    private ValueKind? KindOf(byte number)
    {
        lock (_lock)
        {
            return number < _values.Count ? _values[number].Declared.Kind : null;
        }
    }

    private uint DeclarationCrc()
    {
        lock (_lock)
        {
            return _values.Count == 0 ? 0 : Declaration.Crc(_values.Select(v => v.Declared).ToList());
        }
    }

    private static byte[] Body(Action<WireWriter> write)
    {
        WireWriter w = new WireWriter();
        write(w);
        return w.ToArray();
    }

    public ValueTask DisposeAsync()
    {
        _way.Dispose();
        _seal?.Dispose();
        _open?.Dispose();
        return ValueTask.CompletedTask;
    }
}
