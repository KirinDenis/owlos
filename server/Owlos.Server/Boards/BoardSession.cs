using Owlos.Application;
using Owlos.Domain;
using Owlos.Protocol;

namespace Owlos.Server.Boards;

/// <summary>
/// One controller's session (docs/PROTOCOL.md 7): its keys and its replay
/// window, the server's one message in flight (SET, START, DONE...) and one
/// transfer of chunks - its wiring, or a picture for one of its displays
/// (docs/PROTOCOL.md 8), drawn by the ScreenWorker; to a display the
/// controller draws itself (its HELLO names it, with the key of the layout
/// its firmware was built with), the picture's settings instead - or a
/// firmware over the air, signed by the server's key (docs/PROTOCOL.md 12).
/// A loop of its own handles its items one at a time - a packet, the clock's
/// tick, the news - so its state is never touched by two threads, and a slow
/// database holds up this controller only.
/// </summary>
public sealed class BoardSession
{
    /// <summary>
    /// Packets, ticks and a child's packets going out a session may be behind; past it, they are dropped (the controller sends its
    /// packets again, and the next tick comes). The news and the end are never dropped: a session behind still hears that its key
    /// changed or that it must stop.
    /// </summary>
    public const int Backlog = 256;

    /// <summary>A transfer that failed is started again this much later, this many times in a session.</summary>
    public static readonly TimeSpan TransferPause = TimeSpan.FromSeconds(5);
    public const int TransferTries = 3;

    /// <summary>A firmware's progress is kept and told at most this often.</summary>
    public static readonly TimeSpan FirmwareGap = TimeSpan.FromSeconds(1);

    private readonly UdpGateway _gateway;
    private readonly BoardParts _parts;
    private readonly ILogger _log;
    private readonly SessionInbox _inbox = new(Backlog);
    private readonly Sealer _open;
    private readonly Sealer _seal;
    private readonly ReplayWindow _replay = new();
    private readonly Outbox _outbox = new();
    private readonly DeclarationParts _declareParts = new();
    private readonly Dictionary<byte, WireValue> _wishes = new();
    // The displays its firmware draws itself, by device id, and the key of each one's layout (its HELLO).
    private readonly Dictionary<string, uint> _built = new();
    private uint _seq = 1;
    private IReadOnlyList<DeclaredValue> _declared;
    private bool _declaredKnown;
    private TransferSender? _transfer;
    private TransferStage _stage = TransferStage.None;
    private byte _transferNumber;
    private long _wiringSent;
    private int _transferFailures;
    private DateTimeOffset _transferAfter;
    // The picture going - a frame, or a screen's settings - (its display device, its CRC), and the one that failed last and how often: tried
    // TransferTries times, then not until another is drawn.
    private string _frameDevice = "";
    private uint _frameCrc;
    private uint _frameFailedCrc;
    private int _frameFailures;
    // What each display that draws itself was sent of what only the server knows (docs/PROTOCOL.md 8.2, 8.3), by device id: the CRC of the
    // values and of the histories it kept or refused - the same are not sent again. Forgotten once settings or a frame go to it.
    private readonly Dictionary<string, uint> _valuesSent = new();
    private readonly Dictionary<string, uint> _historiesSent = new();
    // A firmware over the air (docs/PROTOCOL.md 12): the update going, its bytes signed. What became of it is kept once the item that changed
    // it is handled (KeepFirmware), its progress at most once a FirmwareGap. One is looked for when the session starts and when one is sent;
    // once one is written, the controller restarts into it, and no transfer more goes in this session.
    private FirmwareOut? _firmware;
    private bool _firmwareLook = true;
    private bool _firmwareChanged;
    private DateTimeOffset _firmwareKept;
    private int _firmwareFailures;
    private bool _firmwareWritten;
    // The session's first sealed packet was taken: what came of a firmware written before is known.
    private bool _reached;
    private bool _ended;

    public BoardSession(UdpGateway gateway, BoardParts parts, ushort number, HelloTaken taken, LinkKeys keys, BoardPath path, int mtu, DateTimeOffset now,
                        IReadOnlyList<BuiltScreen> built)
    {
        foreach (BuiltScreen b in built)
        {
            if (_built.Count < BuiltScreens.MaxScreens)
            {
                _built.TryAdd(b.Device, b.Key);
            }
        }

        _gateway = gateway;
        _parts = parts;
        _log = parts.Logs.CreateLogger<BoardSession>();
        _open = new Sealer(keys.BoardToServer);
        _seal = new Sealer(keys.ServerToBoard);
        Number = number;
        Thing = taken.Thing;
        Link = taken.Link;
        Path = path;
        Mtu = mtu;
        LastHeard = now;
        _declared = taken.Declared;
        _declaredKnown = !taken.DeclareNow;
    }

    public ushort Number { get; }
    public Guid ThingId => Thing.Id;
    public Thing Thing { get; private set; }
    public ThingLink Link { get; }
    /// <summary>The way to the controller: the address its last packet came from, or its gateway.</summary>
    public BoardPath Path { get; private set; }
    /// <summary>The largest packet the controller takes (its HELLO's mtu, and what its way carries).</summary>
    public int Mtu { get; }
    public DateTimeOffset LastHeard { get; private set; }
    public Task Loop { get; private set; } = Task.CompletedTask;

    private int MaxBody => Mtu - Packets.HeaderSize - Packets.TagSize;

    /// <summary>An item for the loop; false when it is dropped: a packet or a tick the session is Backlog behind, or any item once it is over.</summary>
    public bool Post(SessionItem item) => _inbox.Post(item);

    /// <summary>WELCOME (seq 1), before the loop starts: the only packet sent from outside it.</summary>
    public void Welcome(byte[] serverNonce, Welcome welcome, DateTimeOffset now)
    {
        WireWriter w = new WireWriter();
        welcome.Write(w);
        _gateway.SendTo(Path, _seal.Seal(PacketType.Welcome, Number, 1, PacketFlags.None, serverNonce, w.ToArray()));
        _wiringSent = 0;
        if (Thing.WiringCrc != Thing.BoardWiringCrc)
        {
            _transferAfter = now;
        }
    }

    public void Start(CancellationToken stop) => Loop = Task.Run(() => Run(stop), CancellationToken.None);

    private bool WiringWanted => Thing.WiringCrc != Thing.BoardWiringCrc && _transferFailures < TransferTries;

    /// <summary>The controller runs the wiring the server has: a display's number in a PING or a START means the same device on both sides.</summary>
    private bool WiringInStep => Thing.WiringCrc == Thing.BoardWiringCrc;

    private async Task Run(CancellationToken stop)
    {
        try
        {
            await foreach (SessionItem item in _inbox.ReadAll(stop))
            {
                try
                {
                    await Handle(item);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _log.LogError(e, "controller {Thing}: {Item} failed", ThingId, item.GetType().Name);
                }

                if (_ended)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
        finally
        {
            _inbox.Close();
            _open.Dispose();
            _seal.Dispose();
        }
    }

    private async Task Handle(SessionItem item)
    {
        switch (item)
        {
            case PacketItem p:
                await OnPacket(p.Packet, p.Header, p.Path);
                break;
            case TickItem t:
                await OnTick(t.Now);
                break;
            case LiveItem l:
                await OnLive(l.Event);
                break;
            case ForwardOutItem f:
                Send(PacketType.Forward, Body(w => new ForwardMessage(f.Link, f.Address, f.Packet).Write(w)));
                break;
            case StopItem s:
                await End(s.Reason);
                break;
        }

        await KeepFirmware();
    }

    private DateTimeOffset Now => _parts.Clock.UtcNow;

    private async Task OnPacket(byte[] packet, PacketHeader h, BoardPath path)
    {
        if (h.IsPlain)
        {
            return;
        }

        byte[]? body = _open.Open(packet, h);
        if (body is null || !_replay.Fresh(h.Seq))
        {
            // Not sealed with this session's key, or a packet seen before: dropped without an answer.
            return;
        }

        _replay.Mark(h.Seq);
        DateTimeOffset now = Now;
        // The controller may come from another address now (its router's NAT moved): the seal says it is the controller.
        Path = path;
        LastHeard = now;
        Link.Heard(now, (h.Flags & PacketFlags.Retry) != 0);
        Thing.Heard(now);
        try
        {
            WireReader r = new WireReader(body);
            switch (h.Type)
            {
                case PacketType.Ack:
                    await OnAck(Ack.Read(r), now);
                    break;
                case PacketType.Ping:
                    await OnPing(h, Ping.Read(r));
                    break;
                case PacketType.Declare:
                    await OnDeclare(h, DeclarePart.Read(r));
                    break;
                case PacketType.Report:
                    await OnReport(h, r);
                    break;
                case PacketType.Forward:
                    if (Path.Gateway is null)
                    {
                        ForwardMessage f = ForwardMessage.Read(r);
                        _gateway.Dispatch(f.Inner, BoardPath.Via(this, f.Link, f.Address));
                    }

                    break;
            }
        }
        catch (ProtocolException e)
        {
            _log.LogDebug("controller {Thing}: a {Type} that does not read: {Why}", ThingId, h.Type, e.Message);
        }

        if (!_reached)
        {
            // Sealed with this session's keys: the controller took its WELCOME, and a firmware on trial stays (docs/PROTOCOL.md 12).
            _reached = true;
            await _parts.Firmware.Reached(Thing, now);
        }

        if ((h.Flags & PacketFlags.Bye) != 0)
        {
            await End(LinkEnd.Bye);
        }
    }

    private async Task OnPing(PacketHeader h, Ping ping)
    {
        SendAck(Ack.Clock(h.Seq, Now));
        Result<ReportAnswer> r = await _parts.Ping.Handle(Thing, Link, ping);
        if (!r.Ok)
        {
            _log.LogWarning("controller {Thing}: its PING's values were refused: {Why}", ThingId, r.Error!.Message);
        }

        if (ping.Frames.Count > 0 && WiringInStep)
        {
            // What each display shows: after a restart none (0), and the picture is sent again - or the settings its own screen runs.
            IReadOnlyList<Display> displays = Display.Of(_parts.Catalog, Thing.Wiring);
            foreach (FrameShown f in ping.Frames)
            {
                Display? d = displays.FirstOrDefault(x => x.Number == f.Device);
                if (d is not null)
                {
                    _parts.Frames.Shows(ThingId, d.Device.Id, f.Crc, Now);
                    _parts.Frames.Draws(ThingId, d.Device.Id, new ScreenDrawing(DrawsItself(d, _parts.Frames.Drawn(ThingId, d.Device.Id)), _built.ContainsKey(d.Device.Id),
                                                                    HeldKey(d.Device.Id)));
                }
            }
        }
    }

    private async Task OnDeclare(PacketHeader h, DeclarePart part)
    {
        SendAck(Ack.Of(h.Seq));
        IReadOnlyList<DeclaredValue>? whole = _declareParts.Add(part);
        if (whole is null)
        {
            return;
        }

        string? wrong;
        try
        {
            wrong = await _parts.Declare.Handle(Thing, whole);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Not kept: the session ends, and the controller's next HELLO is asked to DECLARE again.
            _log.LogError(e, "controller {Thing}: its DECLARE could not be kept", ThingId);
            SendError(ErrorCode.NoSession, "again", bye: true);
            await End(LinkEnd.Dropped);
            return;
        }

        if (wrong is not null)
        {
            _log.LogWarning("controller {Thing}: its DECLARE is refused: {Why}", ThingId, wrong);
            SendError(ErrorCode.Refused, "bad declare", bye: true);
            await End(LinkEnd.Dropped);
            return;
        }

        // The wishes waiting were numbered by the declaration before (a new wiring changes the numbers): each goes into this one by
        // its device and name, or is let go. A SET still waiting for its ACK goes again with the new numbers - sent again as it
        // was, it would reach another device.
        if (_outbox.Type == PacketType.Set)
        {
            _outbox.Clear();
        }

        IReadOnlyList<ValueEntry> waiting = BoardReport.Renumber(_declared, whole, _wishes.Select(w => new ValueEntry(w.Key, w.Value)).ToList());
        _wishes.Clear();
        foreach (ValueEntry e in waiting)
        {
            _wishes[e.Number] = e.Value;
        }

        _declared = whole;
        _declaredKnown = true;
    }

    private async Task OnReport(PacketHeader h, WireReader r)
    {
        if (!_declaredKnown)
        {
            // A REPORT before its DECLARE was taken: no ACK, so the controller sends it again.
            return;
        }

        ValueList list = ValueList.Read(r, n => n < _declared.Count ? _declared[n].Kind : null);
        Result<IReadOnlyList<ValueEntry>> wishes = await _parts.Report.Handle(Thing, _declared, list.Entries);
        IReadOnlyList<ValueEntry> open = Array.Empty<ValueEntry>();
        if (wishes.Ok)
        {
            open = wishes.Value!;
        }
        else
        {
            _log.LogWarning("controller {Thing}: its REPORT is refused: {Why}", ThingId, wishes.Error!.Message);
        }

        ValueList carried = ValueList.Split(open, MaxBody - 4)[0];
        foreach (ValueEntry e in carried.Entries)
        {
            _wishes.Remove(e.Number);
        }

        SendAck(Ack.Wishes(h.Seq, carried));
    }

    private async Task OnAck(Ack ack, DateTimeOffset now)
    {
        if (_outbox.Busy)
        {
            PacketType type = _outbox.Type!.Value;
            object? note = _outbox.Note;
            if (_outbox.Acked(ack.Acked))
            {
                if (type == PacketType.Start)
                {
                    await OnStartAck(ack, now);
                }
                else if (type == PacketType.Done)
                {
                    await OnDoneAck(ack, now);
                }
                else if (type == PacketType.Set && note is ValueList sent)
                {
                    foreach (ValueEntry e in sent.Entries)
                    {
                        if (_wishes.TryGetValue(e.Number, out WireValue v) && v == e.Value)
                        {
                            _wishes.Remove(e.Number);
                        }
                    }
                }

                Pump(now);
                return;
            }
        }

        if (_stage == TransferStage.Sending && _transfer is not null && ack.More.Length == 3)
        {
            WireReader m = ack.ReadMore();
            byte transfer = m.U8();
            ushort next = m.U16();
            if (transfer == _transfer.Transfer)
            {
                _transfer.Acked(next);
                if (_transfer.Kind == TransferKind.Firmware && _firmware is not null)
                {
                    _firmware.Update.Progress(Math.Min((long)next * _transfer.Chunk, _transfer.Bytes.Length));
                    _firmwareChanged = true;
                }

                if (_transfer.AllIn)
                {
                    _stage = TransferStage.Finishing;
                    Pump(now);
                }
                else
                {
                    SendChunks(now);
                }
            }
        }
    }

    private async Task OnStartAck(Ack ack, DateTimeOffset now)
    {
        StartStatus status = ack.More.Length > 0 ? (StartStatus)ack.More[0] : StartStatus.Send;
        switch (status)
        {
            case StartStatus.Send:
                _stage = TransferStage.Sending;
                SendChunks(now);
                break;
            case StartStatus.Have when _transfer?.Kind != TransferKind.Firmware:
                await Kept();
                break;
            case StartStatus.Busy:
                TransferOver(now, failed: false);
                break;
            default:
                _log.LogWarning("controller {Thing}: it would not take a transfer of {Bytes} bytes ({Status})", ThingId, _transfer?.Bytes.Length, status);
                if (!NotTaken(ScreenFrames.TooBig, BoardFirmware.NoRoom, now))
                {
                    _transferFailures = TransferTries;
                    TransferOver(now, failed: true);
                }

                break;
        }
    }

    private async Task OnDoneAck(Ack ack, DateTimeOffset now)
    {
        DoneResult result = ack.More.Length > 0 ? (DoneResult)ack.More[0] : DoneResult.Kept;
        if (result == DoneResult.Kept)
        {
            await Kept();
            return;
        }

        _log.LogWarning("controller {Thing}: it did not keep the transfer ({Result})", ThingId, result);
        // refused for good: a firmware on any answer but a CRC that did not hold, which goes again; the rest only when unusable
        bool refused = _transfer?.Kind == TransferKind.Firmware ? result != DoneResult.CrcMismatch : result == DoneResult.Unusable;
        string firmwareWords = result switch
        {
            DoneResult.Unsigned => BoardFirmware.Unsigned,
            DoneResult.Older => BoardFirmware.Older,
            _ => BoardFirmware.NotAnApp,
        };
        if (refused && NotTaken(ScreenFrames.Unusable, firmwareWords, now))
        {
            return;
        }

        if (result == DoneResult.Unusable)
        {
            _transferFailures = TransferTries;
        }

        TransferOver(now, failed: true);
    }

    /// <summary>
    /// The controller will not take what the transfer carries, and sending it again changes nothing: the news is taken as sent, the
    /// picture as refused (pictureProblem), the firmware as refused (firmwareWords). False for the wiring, which has no such end.
    /// </summary>
    private bool NotTaken(string pictureProblem, string firmwareWords, DateTimeOffset now)
    {
        if (IsNews(_transfer?.Kind))
        {
            NewsSent();
        }
        else if (IsPicture(_transfer?.Kind))
        {
            FrameRefused(pictureProblem, now);
        }
        else if (_transfer?.Kind == TransferKind.Firmware)
        {
            FirmwareRefused(firmwareWords, now);
        }
        else
        {
            return false;
        }

        TransferOver(now, failed: false);
        return true;
    }

    /// <summary>A frame, or the settings of a screen the controller draws itself: what one display shows.</summary>
    private static bool IsPicture(TransferKind? kind) => kind is TransferKind.Frame or TransferKind.Screen;

    /// <summary>What only the server knows for a screen the controller draws itself: its other values, its histories.</summary>
    private static bool IsNews(TransferKind? kind) => kind is TransferKind.Values or TransferKind.Histories;

    /// <summary>The display has the values or the histories going now, or would not take them: they are not sent again.</summary>
    private void NewsSent()
    {
        Dictionary<string, uint> sent = _transfer?.Kind == TransferKind.Values ? _valuesSent : _historiesSent;
        sent[_frameDevice] = _frameCrc;
    }

    /// <summary>The controller keeps what the transfer carried: the wiring it runs now, or what its display shows.</summary>
    private async Task Kept()
    {
        if (_transfer?.Kind == TransferKind.Wiring)
        {
            await _parts.Wiring.Taken(Thing, _wiringSent);
            _transferFailures = 0;
        }
        else if (IsPicture(_transfer?.Kind))
        {
            DateTimeOffset now = Now;
            _parts.Frames.Shows(ThingId, _frameDevice, _frameCrc, now);
            _parts.Frames.Draws(ThingId, _frameDevice, new ScreenDrawing(_transfer?.Kind == TransferKind.Screen, _built.ContainsKey(_frameDevice), HeldKey(_frameDevice)));
            _parts.Live.Publish(new LiveEvent(LiveKind.Screen, Thing.OwnerId, ThingId, _frameDevice, LiveScreen.Shown, _frameCrc.ToString("x8"), now));
            _frameFailures = 0;
            // new settings, or a frame: the controller has none of what it was sent for the screen before
            _valuesSent.Remove(_frameDevice);
            _historiesSent.Remove(_frameDevice);
        }
        else if (IsNews(_transfer?.Kind))
        {
            NewsSent();
            _frameFailures = 0;
        }
        else if (_transfer?.Kind == TransferKind.Firmware && _firmware is not null)
        {
            // whole, its signature held, its slot set to start next: the controller restarts into it, on trial
            _firmware.Update.Wrote();
            _firmwareChanged = true;
            _firmwareWritten = true;
            _log.LogInformation("controller {Thing}: firmware {Version} is written, it restarts into it", ThingId, _firmware.Update.Version);
        }

        _transfer = null;
        _stage = TransferStage.None;
    }

    /// <summary>The firmware going would not be taken (the controller's words for why): sending it again changes nothing.</summary>
    private void FirmwareRefused(string words, DateTimeOffset now)
    {
        if (_firmware is not null)
        {
            _firmware.Update.Refuse(words, now);
            _firmwareChanged = true;
        }
    }

    /// <summary>A firmware to send: one waits for the controller (Pump sends none once one is written in this session).</summary>
    private bool FirmwareWanted => _firmware is not null && !_firmware.Update.Over;

    /// <summary>The display will not take the picture drawn last: none is sent to it until another is drawn.</summary>
    private void FrameRefused(string problem, DateTimeOffset now)
    {
        _parts.Frames.Refused(ThingId, _frameDevice, problem, now);
        _parts.Live.Publish(new LiveEvent(LiveKind.Screen, Thing.OwnerId, ThingId, _frameDevice, LiveScreen.Refused, problem, now));
    }

    private void TransferOver(DateTimeOffset now, bool failed)
    {
        if (failed && (IsPicture(_transfer?.Kind) || IsNews(_transfer?.Kind)))
        {
            _frameFailures = _frameFailedCrc == _frameCrc ? _frameFailures + 1 : 1;
            _frameFailedCrc = _frameCrc;
        }
        else if (failed && _transfer?.Kind == TransferKind.Firmware)
        {
            _firmwareFailures++;
            if (_firmwareFailures >= TransferTries && _firmware is not null)
            {
                _firmware.Update.Fail($"It did not get through in {TransferTries} tries: send it again.", now);
                _firmwareChanged = true;
            }
        }
        else if (failed)
        {
            _transferFailures++;
        }

        _transfer = null;
        _stage = TransferStage.None;
        _transferAfter = now + TransferPause;
    }

    private void SendChunks(DateTimeOffset now)
    {
        if (_transfer is null)
        {
            return;
        }

        foreach (int index in _transfer.ToSend(now))
        {
            DataMessage data = _transfer.Data(index);
            Send(PacketType.Data, Body(data.Write), _transfer.IsLast(index) ? PacketFlags.Last : PacketFlags.None);
        }

        if (_transfer.Failed)
        {
            _log.LogWarning("controller {Thing}: a transfer got no answer", ThingId);
            // ERROR 7 leaves the session open: the controller waits, the server starts the transfer again.
            SendError(ErrorCode.TransferFailed, "", bye: false);
            TransferOver(now, failed: true);
        }
    }

    private async Task OnTick(DateTimeOffset now)
    {
        if (now - LastHeard >= _gateway.Silence)
        {
            await End(LinkEnd.Silent);
            return;
        }

        if (_outbox.Lost(now))
        {
            PacketType type = _outbox.Type!.Value;
            _outbox.Clear();
            if (type is PacketType.Start or PacketType.Done)
            {
                TransferOver(now, failed: true);
            }
        }
        else if (_outbox.DueAgain(now))
        {
            SendMessage(now);
        }

        if (_stage == TransferStage.Sending)
        {
            SendChunks(now);
        }

        Pump(now);
    }

    /// <summary>
    /// The server's next message, when none waits for its ACK: a transfer's DONE, the wishes, the wiring's START, a firmware's START, a
    /// picture's START - none more once a firmware is written: the controller restarts into it.
    /// </summary>
    private void Pump(DateTimeOffset now)
    {
        if (_outbox.Busy || _ended)
        {
            return;
        }

        if (_stage == TransferStage.Finishing && _transfer is not null)
        {
            _outbox.Put(PacketType.Done, Body(new DoneMessage(_transfer.Transfer).Write), _transfer);
            SendMessage(now);
            return;
        }

        if (_wishes.Count > 0 && _declaredKnown)
        {
            List<ValueEntry> entries = _wishes.Select(w => new ValueEntry(w.Key, w.Value)).ToList();
            ValueList first = ValueList.Split(entries, MaxBody)[0];
            _outbox.Put(PacketType.Set, Body(first.Write), first);
            SendMessage(now);
            return;
        }

        if (_firmwareWritten)
        {
            return;
        }

        // a new transfer: none going, and the pause after the last one is over
        if (_stage != TransferStage.None || now < _transferAfter)
        {
            return;
        }

        if (WiringWanted)
        {
            _wiringSent = Thing.WiringCrc;
            StartTransfer(TransferKind.Wiring, 0, WiringBytes.Of(Thing.Wiring), now);
            return;
        }

        if (FirmwareWanted)
        {
            // into the app slot it does not run from, checked by the key and the signature its START carries
            FirmwareOut fw = _firmware!;
            StartTransfer(TransferKind.Firmware, 0, fw.Bytes, now, fw.Key, fw.Signature);
            fw.Update.Begin(now);
            _firmwareChanged = true;
            return;
        }

        if (WiringInStep && NextPicture() is { } next)
        {
            _frameDevice = next.Display.Device.Id;
            _frameCrc = next.Crc;
            StartTransfer(next.Kind, next.Display.Number, next.Bytes, now);
        }
    }

    /// <summary>A new transfer, its START sent: a firmware's carries the key that signed it and its signature.</summary>
    private void StartTransfer(TransferKind kind, byte device, byte[] bytes, DateTimeOffset now, byte[]? key = null, byte[]? signature = null)
    {
        _transferNumber = _transferNumber == byte.MaxValue ? (byte)1 : (byte)(_transferNumber + 1);
        _transfer = new TransferSender(_transferNumber, kind, device, bytes, Packets.ChunkFor(Mtu));
        _stage = TransferStage.Starting;
        StartMessage start = _transfer.Start() with { Key = key, Signature = signature };
        _outbox.Put(PacketType.Start, Body(start.Write), _transfer);
        SendMessage(now);
    }

    /// <summary>
    /// The first display that does not show what was drawn for it last - unless it refused that, or it failed too often: the frame, or
    /// for a display the controller draws itself, the settings of its screen; once it runs them, what only the server knows for it.
    /// </summary>
    private (Display Display, TransferKind Kind, byte[] Bytes, uint Crc)? NextPicture()
    {
        foreach (Display d in Display.Of(_parts.Catalog, Thing.Wiring))
        {
            DrawnScreen? drawn = _parts.Frames.Drawn(ThingId, d.Device.Id);
            if (drawn is null)
            {
                continue;
            }

            TransferKind kind = TransferKind.Frame;
            byte[] bytes = drawn.Frame.Bytes;
            uint crc = drawn.Frame.Crc;
            ScreenBuild? itself = DrawsItself(d, drawn) ? drawn.Build : null;
            if (itself is not null)
            {
                kind = TransferKind.Screen;
                bytes = itself.Settings;
                crc = itself.SettingsCrc;
            }
            else if (drawn.Frame.Width != d.Width || drawn.Frame.Height != d.Height)
            {
                continue;
            }

            ShownScreen? shown = _parts.Frames.Shown(ThingId, d.Device.Id);
            if (itself is not null && shown is not null && shown.Crc == crc && News(d, itself) is { } news)
            {
                return news;
            }

            if (shown is not null && (shown.Crc == crc || shown.Problem.Length > 0))
            {
                continue;
            }

            if (Failed(crc))
            {
                continue;
            }

            return (d, kind, bytes, crc);
        }

        return null;
    }

    /// <summary>What only the server knows for a screen the controller runs the settings of, when it has not had it: its values, its histories.</summary>
    private (Display Display, TransferKind Kind, byte[] Bytes, uint Crc)? News(Display d, ScreenBuild build)
    {
        if (build.Values is { Length: > 0 } values && Sent(_valuesSent, d.Device.Id) != build.ValuesCrc && !Failed(build.ValuesCrc))
        {
            return (d, TransferKind.Values, values, build.ValuesCrc);
        }

        if (build.Histories is { Length: > 0 } histories && Sent(_historiesSent, d.Device.Id) != build.HistoriesCrc && !Failed(build.HistoriesCrc))
        {
            return (d, TransferKind.Histories, histories, build.HistoriesCrc);
        }

        return null;
    }

    private static uint? Sent(Dictionary<string, uint> sent, string device) => sent.TryGetValue(device, out uint crc) ? crc : null;

    /// <summary>These bytes for a display failed TransferTries times: not again until others are drawn.</summary>
    private bool Failed(uint crc) => crc == _frameFailedCrc && _frameFailures >= TransferTries;

    /// <summary>The key of the layout this controller's firmware holds for the display (its HELLO's), 0 when it holds none.</summary>
    private uint HeldKey(string device) => _built.TryGetValue(device, out uint key) ? key : 0;

    /// <summary>Its firmware was built with this display's screen as it is laid out now: the controller draws it itself, from its settings.</summary>
    private bool DrawsItself(Display d, DrawnScreen? drawn) =>
        drawn?.Build is { } b && _built.TryGetValue(d.Device.Id, out uint key) && key == b.Key;

    private async Task OnLive(LiveEvent e)
    {
        DateTimeOffset now = Now;
        switch (e.Kind)
        {
            case LiveKind.Wish:
                for (int i = 0; i < _declared.Count && i <= byte.MaxValue; i++)
                {
                    DeclaredValue d = _declared[i];
                    if (d.Device == e.Driver && d.Name == e.Name && d.Writable && WireValue.FromInvariant(d.Kind, e.Value) is { } v)
                    {
                        _wishes[(byte)i] = v;
                        break;
                    }
                }

                Pump(now);
                break;
            case LiveKind.Wiring:
                if (await _parts.Things.ById(ThingId) is { } fresh)
                {
                    Thing.Rewire(fresh.Wiring, fresh.WiringCrc);
                    _transferFailures = 0;
                    _transferAfter = now;
                    Pump(now);
                }

                break;
            case LiveKind.Screen:
                // A new picture for one of its displays (the gateway passes only "drawn" on).
                Pump(now);
                break;
            case LiveKind.Update:
                // A firmware was sent to it over the air: KeepFirmware takes it, once none is going.
                _firmwareLook = true;
                break;
            case LiveKind.Key:
                SendError(ErrorCode.WrongKey, "new key", bye: true);
                await End(LinkEnd.KeyChanged);
                break;
            case LiveKind.Removed:
                SendError(ErrorCode.UnknownController, "removed", bye: true);
                await End(null);
                break;
            case LiveKind.Refused:
                SendError(ErrorCode.Refused, "blocked", bye: true);
                await End(LinkEnd.Dropped);
                break;
        }
    }

    /// <summary>The session is over: out of the table, and its link ended with the reason (none: it was ended elsewhere, or is gone).</summary>
    private async Task End(string? reason)
    {
        if (_ended)
        {
            return;
        }

        _ended = true;
        // A new HELLO may have taken the controller already: then its link was ended there, and this session goes quietly.
        bool current = ReferenceEquals(_gateway.Table.ByThing(ThingId), this);
        _gateway.Table.Remove(this);
        if (current && _firmware is not null && _firmware.Update.State == UpdateState.Sending)
        {
            // its next session sends it again, from the start; a session that took over already has it
            _firmware.Update.Wait("The link ended while it was sent: it goes again once the controller is back.");
            await _parts.Firmware.Keep(_firmware.Update, Now);
        }

        _firmware = null;
        if (reason is not null && current)
        {
            await _parts.Gone.Handle(Thing, Link, reason);
        }
    }

    /// <summary>
    /// What became of the firmware going is kept, and the panel told - its progress at most once a FirmwareGap; once none is going,
    /// the one waiting for the controller, when one may be, is taken (BoardFirmware.Next).
    /// </summary>
    private async Task KeepFirmware()
    {
        if (_ended)
        {
            return;
        }

        DateTimeOffset now = Now;
        if (_firmware is not null && _firmwareChanged && (_firmware.Update.State != UpdateState.Sending || now - _firmwareKept >= FirmwareGap))
        {
            _firmwareChanged = false;
            _firmwareKept = now;
            await _parts.Firmware.Keep(_firmware.Update, now);
        }

        if (_firmware is not null && !_firmwareChanged && _firmware.Update.State is not (UpdateState.Waiting or UpdateState.Sending))
        {
            // written, refused or failed: over for this session
            _firmware = null;
        }

        if (_firmwareLook && _firmware is null && !_firmwareWritten)
        {
            _firmwareLook = false;
            _firmware = await _parts.Firmware.Next(Thing, now);
            _firmwareFailures = 0;
            if (_firmware is not null)
            {
                Pump(now);
            }
        }
    }

    private void SendMessage(DateTimeOffset now)
    {
        PacketFlags flags = _outbox.Flags | (_outbox.Sends > 0 ? PacketFlags.Retry : PacketFlags.None);
        uint seq = Send(_outbox.Type!.Value, _outbox.Body, flags);
        _outbox.Sent(seq, now);
    }

    private void SendAck(Ack ack) => Send(PacketType.Ack, Body(ack.Write));

    /// <summary>An ERROR inside the session (sealed); with BYE when the server ends the session with it.</summary>
    private void SendError(ErrorCode code, string text, bool bye) =>
        Send(PacketType.Error, Body(new ErrorMessage(code, text).Write), bye ? PacketFlags.Bye : PacketFlags.None);

    private uint Send(PacketType type, byte[] body, PacketFlags flags = PacketFlags.None)
    {
        uint seq = ++_seq;
        _gateway.SendTo(Path, _seal.Seal(type, Number, seq, flags, ReadOnlySpan<byte>.Empty, body));
        return seq;
    }

    private static byte[] Body(Action<WireWriter> write)
    {
        WireWriter w = new WireWriter();
        write(w);
        return w.ToArray();
    }
}
