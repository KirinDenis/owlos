using Owlos.Protocol;

namespace Owlos.Tests;

// docs/PROTOCOL.md 5, 6, 10: every message, the wiring's bytes and the setup line, there and back.

public class MessageTests
{
    private static T Again<T>(Action<WireWriter> write, Func<WireReader, T> read)
    {
        WireWriter w = new WireWriter();
        write(w);
        WireReader r = new WireReader(w.ToArray());
        T back = read(r);
        Assert.True(r.AtEnd);
        return back;
    }

    [Fact]
    public void Hello_says_whose_firmware_it_takes_over_the_air_after_its_screens_none_when_it_draws_none()
    {
        byte[] signer = Enumerable.Range(1, Hello.SignerBytes).Select(i => (byte)i).ToArray();
        Hello plain = new Hello(41, 2, "esp32", "0.1.0", "", new byte[6], 1, 0, 0, 1400);
        Hello signed = plain with { Signer = signer };
        WireWriter w = new WireWriter();
        signed.Write(w);
        WireWriter p = new WireWriter();
        plain.Write(p);
        Assert.Equal(p.ToArray().Length + 1 + Hello.SignerBytes, w.ToArray().Length);   // a count of no screens, then the signer
        Hello back = Again(signed.Write, Hello.Read);
        Assert.Equal(signer, back.Signer);
        Assert.Empty(back.Built);
        Assert.Equal("AQIDBAUGBwgJCgsMDQ4PEA", back.SignerText);
        Hello both = signed with { Screens = new[] { new BuiltScreen("lcd1", 0x8759b405) } };
        Hello again = Again(both.Write, Hello.Read);
        Assert.Equal("lcd1", Assert.Single(again.Built).Device);
        Assert.Equal(signer, again.Signer);
        // zeros: a firmware that takes none; and a HELLO from before signers has none
        Assert.Equal("", Again((plain with { Signer = new byte[Hello.SignerBytes] }).Write, Hello.Read).SignerText);
        Assert.Null(Again(plain.Write, Hello.Read).Signer);
        Assert.Equal("", plain.SignerText);
    }

    [Fact]
    public void A_firmwares_START_carries_its_key_and_its_signature_and_needs_both()
    {
        byte[] key = Enumerable.Range(0, StartMessage.KeyBytes).Select(i => (byte)(i + 4)).ToArray();
        byte[] signature = Enumerable.Range(0, StartMessage.SignatureBytes).Select(i => (byte)(255 - i)).ToArray();
        StartMessage start = new StartMessage(3, TransferKind.Firmware, 0, 912_384, 0x01020304, 1366, 668, key, signature);
        StartMessage back = Again(start.Write, StartMessage.Read);
        Assert.Equal(TransferKind.Firmware, back.Kind);
        Assert.Equal(key, back.Key);
        Assert.Equal(signature, back.Signature);
        Assert.Equal(start with { Key = back.Key, Signature = back.Signature }, back);
        Assert.Throws<ArgumentException>(() => (start with { Signature = null }).Write(new WireWriter()));
        Assert.Throws<ArgumentException>(() => (start with { Key = key[..64] }).Write(new WireWriter()));
        // a kind past the firmware's is none
        WireWriter w = new WireWriter();
        start.Write(w);
        byte[] bytes = w.ToArray();
        bytes[1] = 7;
        Assert.Throws<ProtocolException>(() => StartMessage.Read(new WireReader(bytes)));
    }

    [Fact]
    public void Hello_and_welcome_go_and_come_back_whole()
    {
        Hello hello = new Hello(41, 2, "esp32s3", "0.1.0", "devkitc", new byte[] { 1, 2, 3, 4, 5, 6 }, 15, 0xDEADBEEF, 7, 1400);
        Hello back = Again(hello.Write, Hello.Read);
        Assert.Equal(hello.Chip, back.Chip);
        Assert.Equal(hello.Mac, back.Mac);
        Assert.Equal(hello with { Mac = back.Mac }, back);
        Welcome welcome = new Welcome(1_766_000_000_000, 20, 10, 0x1234, true);
        Assert.Equal(welcome, Again(welcome.Write, Welcome.Read));

        Guid id = Guid.Parse("0193f1e2-3c4d-7e8f-9a0b-1c2d3e4f5a6b");
        byte[] nonce = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        byte[] prefix = new HelloPrefix(1, id, nonce).ToBytes();
        Assert.Equal(new byte[] { 0x01, 0x01, 0x93, 0xf1, 0xe2 }, prefix[..5]);  // the id in its text order
        using Sealer sealer = new Sealer(KeyDerivation.Hello(new byte[32], nonce));
        byte[] packet = sealer.Seal(PacketType.Hello, 0, 0, PacketFlags.None, prefix, Array.Empty<byte>());
        Assert.True(PacketHeader.TryRead(packet, out PacketHeader h));
        HelloPrefix read = HelloPrefix.Of(packet, h)!;
        Assert.Equal(id, read.Controller);
        Assert.Equal(nonce, read.BoardNonce);
    }

    [Fact]
    public void Hello_names_the_screens_its_firmware_draws_itself_after_all_an_older_server_reads()
    {
        Hello plain = new Hello(41, 2, "esp32", "0.1.0", "", new byte[6], 1, 0, 0, 1400);
        Hello built = plain with { Screens = new[] { new BuiltScreen("lcd1", 0x8759b405) } };
        WireWriter a = new WireWriter();
        plain.Write(a);
        WireWriter b = new WireWriter();
        built.Write(b);
        byte[] before = a.ToArray();
        byte[] after = b.ToArray();

        Assert.Equal(before, after[..before.Length]);
        Assert.Equal(1 + 1 + 4 + 4, after.Length - before.Length);    // a count; the id "lcd1" as a str8; its key
        Assert.Equal(new BuiltScreen("lcd1", 0x8759b405), Assert.Single(Again(built.Write, Hello.Read).Built));
        Assert.Empty(Again(plain.Write, Hello.Read).Built);
    }

    [Fact]
    public void A_ping_carries_the_health_and_the_frames_shown()
    {
        Ping ping = new Ping(3600, 180_000, 150_000, -61, 6, new byte[] { 192, 168, 1, 23 }, "Home", new byte[] { 9, 8, 7, 6, 5, 4 }, 452,
                             new[] { new FrameShown(2, 0xCAFE) });
        Ping back = Again(ping.Write, Ping.Read);
        Assert.Equal(-61, back.Rssi);
        Assert.Equal("Home", back.Ssid);
        Assert.Equal(new byte[] { 192, 168, 1, 23 }, back.Ip);
        Assert.Equal(0xCAFEu, Assert.Single(back.Frames).Crc);
    }

    [Fact]
    public void A_declaration_splits_into_parts_that_fit_and_comes_back_whole()
    {
        List<DeclaredValue> values = ManyValues("value_with_a_long_name_");
        IReadOnlyList<DeclarePart> parts = Declaration.Split(values, Packets.MaxBody);
        Assert.True(parts.Count > 1);
        foreach (DeclarePart p in parts)
        {
            WireWriter w = new WireWriter();
            p.Write(w);
            Assert.True(w.Length <= Packets.MaxBody);
        }

        // One after another from 0, as a controller sends them; each part sent again, late, changes nothing.
        DeclarationParts collect = new DeclarationParts();
        IReadOnlyList<DeclaredValue>? whole = null;
        for (int i = 0; i < parts.Count; i++)
        {
            whole = collect.Add(Again(parts[i].Write, DeclarePart.Read));
            if (i > 0 && whole is null)
            {
                Assert.Null(collect.Add(Again(parts[i - 1].Write, DeclarePart.Read)));
            }
        }

        Assert.NotNull(whole);
        Assert.Equal(values, whole);
        Assert.Equal(Declaration.Crc(values), Declaration.Crc(whole!));
        Assert.Equal(values, Declaration.FromEntries(Declaration.Entries(values)));
    }

    [Fact]
    public void A_last_part_sent_again_after_a_lost_ack_stays_out_of_the_next_declaration()
    {
        IReadOnlyList<DeclarePart> before = Declaration.Split(ManyValues("before_"), Packets.MaxBody);
        List<DeclaredValue> after = ManyValues("after_");
        IReadOnlyList<DeclarePart> next = Declaration.Split(after, Packets.MaxBody);
        Assert.Equal(before.Count, next.Count);

        DeclarationParts collect = new DeclarationParts();
        IReadOnlyList<DeclaredValue>? whole = null;
        foreach (DeclarePart p in before)
        {
            whole = collect.Add(p);
        }

        Assert.NotNull(whole);
        // its ACK was lost: the controller sends the last part again, and the server has it after the whole one
        Assert.Null(collect.Add(before[^1]));
        whole = null;
        foreach (DeclarePart p in next)
        {
            whole = collect.Add(p);
            if (p != next[^1])
            {
                Assert.Null(whole);
            }
        }

        Assert.Equal(after, whole);
    }

    private static List<DeclaredValue> ManyValues(string name)
    {
        List<DeclaredValue> values = new List<DeclaredValue>();
        for (int i = 0; i < 128; i++)
        {
            values.Add(new DeclaredValue("device_" + (i / 4), name + i + "_with_a_long_name", (ValueKind)(i % 4), i % 3 == 0, "unit"));
        }

        return values;
    }

    [Fact]
    public void Values_travel_by_their_declared_kind_and_read_back_in_one_written_form()
    {
        ValueList list = new ValueList(new[]
        {
            new ValueEntry(0, WireValue.OfFloat(21.3f)),
            new ValueEntry(1, WireValue.OfInt(-40)),
            new ValueEntry(2, WireValue.OfBool(true)),
            new ValueEntry(3, WireValue.OfText("ok")),
        });
        ValueKind[] kinds = { ValueKind.Float, ValueKind.Int, ValueKind.Bool, ValueKind.Text };
        ValueList back = Again(list.Write, r => ValueList.Read(r, n => n < kinds.Length ? kinds[n] : null));
        Assert.Equal(new[] { "21.3", "-40", "true", "ok" }, back.Entries.Select(e => e.Value.ToInvariant()));
        Assert.Null(WireValue.OfFloat(float.NaN).ToInvariant());                 // a sensor's NaN is no value
        Assert.Equal(1013.25f, WireValue.FromInvariant(ValueKind.Float, "1013.25")!.Value.Float);
        Assert.Null(WireValue.FromInvariant(ValueKind.Int, "3000000000"));       // beyond an i32
        Assert.Null(WireValue.FromInvariant(ValueKind.Bool, "yes"));
        Assert.Throws<ProtocolException>(() => ValueList.Read(new WireReader(new byte[] { 1, 9, 0 }), n => null));
    }

    [Fact]
    public void A_long_list_of_wishes_splits_to_fit()
    {
        List<ValueEntry> entries = Enumerable.Range(0, 100).Select(i => new ValueEntry((byte)i, WireValue.OfText(new string('w', 40)))).ToList();
        IReadOnlyList<ValueList> lists = ValueList.Split(entries, 600);
        Assert.True(lists.Count > 1);
        Assert.Equal(100, lists.Sum(l => l.Entries.Count));
        Assert.Single(ValueList.Split(Array.Empty<ValueEntry>(), 600));         // nothing to wish is one empty list
    }

    [Fact]
    public void The_transfer_and_error_messages_go_and_come_back()
    {
        StartMessage start = new StartMessage(9, TransferKind.Frame, 2, 61_234, 0xABCDEF01, 1366, 45);
        Assert.Equal(start, Again(start.Write, StartMessage.Read));
        DataMessage data = new DataMessage(9, 44, new byte[] { 5, 6, 7 });
        DataMessage dataBack = Again(data.Write, DataMessage.Read);
        Assert.Equal(data.Bytes, dataBack.Bytes);
        Assert.Equal(new DoneMessage(9), Again(new DoneMessage(9).Write, DoneMessage.Read));
        Assert.Equal(new ConfigMessage(30, 0), Again(new ConfigMessage(30, 0).Write, ConfigMessage.Read));
        ErrorMessage error = new ErrorMessage(ErrorCode.WrongKey, "wrong key");
        Assert.Equal(error, Again(error.Write, ErrorMessage.Read));
        ForwardMessage forward = new ForwardMessage(ForwardLink.EspNow, new byte[] { 1, 2, 3, 4, 5, 6 }, new byte[] { 0x4F, 0x57 });
        ForwardMessage forwardBack = Again(forward.Write, ForwardMessage.Read);
        Assert.Equal(forward.Inner, forwardBack.Inner);
        Ack ack = Ack.Chunk(77, 9, 12);
        Ack ackBack = Again(ack.Write, Ack.Read);
        WireReader more = ackBack.ReadMore();
        Assert.Equal(77u, ackBack.Acked);
        Assert.Equal(9, more.U8());
        Assert.Equal(12, more.U16());
    }

    [Fact]
    public void A_wiring_has_one_set_of_bytes_and_its_crc()
    {
        WiredDevice dht = new WiredDevice("dht1", "dht", WiredDevice.OwnPins, new[] { new WiredPin("data", 4) }, new[] { new WiredOption("model", 22) });
        WiredDevice relay = new WiredDevice("relay1", "relay", WiredDevice.PartnerPins, new[] { new WiredPin("out", 7) }, Array.Empty<WiredOption>());
        byte[] bytes = Wiring.Encode(new[] { dht, relay });
        IReadOnlyList<WiredDevice> back = Wiring.Decode(bytes);
        Assert.Equal(2, back.Count);
        Assert.Equal("dht", back[0].Driver);
        Assert.Equal(4, back[0].Pins[0].Gpio);
        Assert.Equal(22, back[0].Options[0].Value);
        Assert.Equal(WiredDevice.PartnerPins, back[1].Place);
        Assert.Equal(Wiring.Crc(new[] { dht, relay }), Crc32.Of(bytes));
        Assert.NotEqual(0u, Wiring.Crc(Array.Empty<WiredDevice>()));            // even an empty wiring is a wiring
        Assert.Throws<ProtocolException>(() => Wiring.Decode(bytes.Concat(new byte[] { 0 }).ToArray()));
        Assert.Throws<ProtocolException>(() => Wiring.Decode(new byte[] { 2, 0 }));
    }

    [Fact]
    public void The_setup_line_is_five_words_and_says_all_a_controller_needs()
    {
        Guid id = Guid.Parse("0193f1e2-3c4d-7e8f-9a0b-1c2d3e4f5a6b");
        string secret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8";
        SetupLine line = new SetupLine("owlos.example.com", 8845, id, secret);
        string text = line.Format();
        Assert.Equal("owl1 owlos.example.com 8845 0193f1e23c4d7e8f9a0b1c2d3e4f5a6b " + secret, text);
        Assert.Equal(line, SetupLine.Parse("  " + text.Replace(" ", "   ") + " "));
        Assert.Equal(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray(), SetupLine.SecretBytes(secret));
        Assert.Null(SetupLine.Parse("owl2 h 8845 0193f1e23c4d7e8f9a0b1c2d3e4f5a6b " + secret));
        Assert.Null(SetupLine.Parse("owl1 h 0 0193f1e23c4d7e8f9a0b1c2d3e4f5a6b " + secret));
        Assert.Null(SetupLine.Parse("owl1 h 8845 not-an-id " + secret));
        Assert.Null(SetupLine.Parse("owl1 h 8845 0193f1e23c4d7e8f9a0b1c2d3e4f5a6b short"));
        Assert.Null(SetupLine.SecretBytes(secret[..42] + "*"));
    }
}
