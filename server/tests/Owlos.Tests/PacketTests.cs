using System.Text;
using Owlos.Protocol;

namespace Owlos.Tests;

// docs/PROTOCOL.md 1-4: the checks, the framing, the header, the keys and the seal.

public class PacketTests
{
    private static readonly byte[] Nine = Encoding.ASCII.GetBytes("123456789");

    [Fact]
    public void The_checks_are_the_standard_ones()
    {
        Assert.Equal(0xCBF43926u, Crc32.Of(Nine));                              // zlib's CRC32
        Assert.Equal(0x29B1, Crc16.Of(Nine));                                   // CRC-16/CCITT-FALSE
        uint crc = Crc32.Add(Crc32.Start, Nine.AsSpan(0, 4));
        crc = Crc32.Add(crc, Nine.AsSpan(4));
        Assert.Equal(0xCBF43926u, Crc32.End(crc));                              // the same in pieces
    }

    [Fact]
    public void Cobs_takes_the_zeros_out_and_puts_them_back()
    {
        Assert.Equal(new byte[] { 0x01, 0x01 }, Cobs.Encode(new byte[] { 0x00 }));
        Assert.Equal(new byte[] { 0x03, 0x11, 0x22, 0x02, 0x33 }, Cobs.Encode(new byte[] { 0x11, 0x22, 0x00, 0x33 }));
        Random random = new Random(7);
        foreach (int size in new[] { 0, 1, 253, 254, 255, 256, 600, 1400 })
        {
            byte[] data = new byte[size];
            random.NextBytes(data);
            for (int i = 0; i < size; i += 9)
            {
                data[i] = 0;
            }

            byte[] encoded = Cobs.Encode(data);
            Assert.DoesNotContain((byte)0, encoded);
            Assert.Equal(data, Cobs.Decode(encoded));
        }

        byte[] run = Enumerable.Repeat((byte)0x5A, 700).ToArray();             // long blocks with no zero
        Assert.Equal(run, Cobs.Decode(Cobs.Encode(run)));
        Assert.Null(Cobs.Decode(new byte[] { 0x05, 0x11 }));                    // a block past the end
    }

    [Fact]
    public void A_uart_frame_ends_in_a_zero_and_a_broken_one_is_refused()
    {
        byte[] packet = PlainPacket.Make(PacketType.Report, 0, 3, PacketFlags.None, new byte[] { 1, 0, 0, 2, 0 });
        byte[] frame = UartFrame.Encode(packet);
        Assert.Equal(0, frame[^1]);
        Assert.DoesNotContain((byte)0, frame[..^1]);
        Assert.Equal(packet, UartFrame.Decode(frame.AsSpan(0, frame.Length - 1)));
        frame[3] ^= 0x10;
        Assert.Null(UartFrame.Decode(frame.AsSpan(0, frame.Length - 1)));
    }

    [Fact]
    public void A_header_is_15_bytes_and_a_datagram_must_fit_it_exactly()
    {
        byte[] packet = PlainPacket.Make(PacketType.Error, 0, 0, PacketFlags.None, new byte[] { 1, 0 });
        Assert.Equal(17, packet.Length);
        Assert.Equal("OWLS", Encoding.ASCII.GetString(packet, 0, 4));
        Assert.True(PacketHeader.TryRead(packet, out PacketHeader h));
        Assert.Equal(PacketType.Error, h.Type);
        Assert.True(h.IsPlain);
        Assert.Equal(2, h.Length);
        Assert.False(PacketHeader.TryRead(packet.AsSpan(0, 16), out _));        // shorter than it says
        Assert.False(PacketHeader.TryRead(packet.Concat(new byte[] { 9 }).ToArray(), out _));
        byte[] alien = (byte[])packet.Clone();
        alien[0] = 0xBE;                                                        // ViewOwl's magic, say
        Assert.False(PacketHeader.TryRead(alien, out _));
        Assert.False(PacketHeader.TryRead(new byte[1401], out _));
    }

    [Fact]
    public void A_sealed_packet_opens_with_its_key_only_and_not_once_changed()
    {
        byte[] key = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        byte[] prefix = new byte[16];
        prefix[3] = 0x42;
        byte[] body = Encoding.UTF8.GetBytes("twenty-one and a half");
        using Sealer sealer = new Sealer(key);
        byte[] packet = sealer.Seal(PacketType.Welcome, 77, 1, PacketFlags.None, prefix, body);
        Assert.Equal(15 + 16 + body.Length + 16, packet.Length);
        Assert.True(PacketHeader.TryRead(packet, out PacketHeader h));
        Assert.Equal(body, sealer.Open(packet, h));
        Assert.DoesNotContain("twenty", Encoding.ASCII.GetString(packet));     // the body is not readable
        Assert.Equal(0x42, packet[15 + 3]);                                     // the prefix is

        for (int at = 0; at < packet.Length; at += 5)
        {
            byte[] changed = (byte[])packet.Clone();
            changed[at] ^= 0x01;
            if (PacketHeader.TryRead(changed, out PacketHeader ch))
            {
                Assert.Null(sealer.Open(changed, ch));                          // header, prefix, body or tag: any byte
            }
        }

        byte[] otherKey = (byte[])key.Clone();
        otherKey[0] ^= 0xFF;
        using Sealer other = new Sealer(otherKey);
        Assert.Null(other.Open(packet, h));
    }

    [Fact]
    public void Every_session_gets_keys_of_its_own()
    {
        byte[] secret = Enumerable.Range(0, 32).Select(i => (byte)(i * 7)).ToArray();
        byte[] boardNonce = Enumerable.Repeat((byte)1, 16).ToArray();
        byte[] serverNonce = Enumerable.Repeat((byte)2, 16).ToArray();
        LinkKeys a = KeyDerivation.Link(secret, boardNonce, serverNonce);
        Assert.Equal(16, a.BoardToServer.Length);
        Assert.NotEqual(a.BoardToServer, a.ServerToBoard);
        Assert.Equal(a.BoardToServer, KeyDerivation.Link(secret, boardNonce, serverNonce).BoardToServer);
        serverNonce[0] = 3;
        Assert.NotEqual(a.BoardToServer, KeyDerivation.Link(secret, boardNonce, serverNonce).BoardToServer);
        Assert.NotEqual(KeyDerivation.Hello(secret, boardNonce), a.BoardToServer);
    }

    [Fact]
    public void Hkdf_and_gcm_match_their_published_vectors()
    {
        // RFC 5869, test case 1 - the C firmware checks the same numbers.
        byte[] okm = new byte[42];
        System.Security.Cryptography.HKDF.DeriveKey(System.Security.Cryptography.HashAlgorithmName.SHA256,
            Enumerable.Repeat((byte)0x0b, 22).ToArray(), okm, Convert.FromHexString("000102030405060708090a0b0c"),
            Convert.FromHexString("f0f1f2f3f4f5f6f7f8f9"));
        Assert.Equal("3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865", Convert.ToHexStringLower(okm));

        // The GCM specification, test case 2: key, nonce and one block of zeros.
        using System.Security.Cryptography.AesGcm gcm = new System.Security.Cryptography.AesGcm(new byte[16], 16);
        byte[] cipher = new byte[16];
        byte[] tag = new byte[16];
        gcm.Encrypt(new byte[12], new byte[16], cipher, tag);
        Assert.Equal("0388dace60b6a392f328c2b971b2fe78", Convert.ToHexStringLower(cipher));
        Assert.Equal("ab6e47d42cec13bdf53a67b21257bddf", Convert.ToHexStringLower(tag));
    }

    [Fact]
    public void The_replay_window_opens_each_seq_once()
    {
        ReplayWindow w = new ReplayWindow();
        Assert.False(w.Fresh(0));                                               // 0 is HELLO's, never a session's
        Assert.True(w.Fresh(1));
        w.Mark(1);
        Assert.False(w.Fresh(1));
        w.Mark(5);                                                              // 2..4 still on their way
        Assert.True(w.Fresh(3));
        w.Mark(3);
        Assert.False(w.Fresh(3));
        Assert.True(w.Fresh(2));
        w.Mark(100);
        Assert.False(w.Fresh(36));                                              // older than the 64 behind
        Assert.True(w.Fresh(37));
        Assert.False(w.Fresh(100));
        Assert.True(w.Fresh(101));
        w.Mark(1000);
        Assert.False(w.Fresh(100));
    }

    [Fact]
    public void A_plain_error_is_never_larger_than_what_it_answers()
    {
        string text = new string('x', 300);
        foreach (int size in new[] { 31, 40, 64, 76, 1400 })
        {
            byte[] error = ErrorMessage.PlainFor(ErrorCode.NoSession, text, size);
            Assert.True(error.Length <= size, $"{error.Length} > {size}");
            Assert.True(PacketHeader.TryRead(error, out PacketHeader h));
            Assert.True(h.IsPlain);
            Assert.Equal(ErrorCode.NoSession, ErrorMessage.Read(new WireReader(PlainPacket.Body(error, h))).Code);
        }
    }

    [Fact]
    public void A_plain_error_to_a_hello_says_its_nonce_back_and_still_fits()
    {
        byte[] nonce = new byte[Packets.NonceSize];
        for (int i = 0; i < nonce.Length; i++)
        {
            nonce[i] = (byte)(0xA0 + i);
        }

        string text = new string('x', 300);
        foreach (int size in new[] { Packets.HeaderSize + Packets.HelloPrefixSize, 64, 76, 1400 })
        {
            byte[] error = ErrorMessage.PlainFor(ErrorCode.Refused, text, size, nonce);
            Assert.True(error.Length <= size, $"{error.Length} > {size}");
            Assert.True(PacketHeader.TryRead(error, out PacketHeader h));
            WireReader r = new WireReader(PlainPacket.Body(error, h));
            Assert.Equal(ErrorCode.Refused, ErrorMessage.Read(r).Code);
            Assert.Equal(nonce, ErrorMessage.NonceOf(r));
            Assert.True(r.AtEnd);
        }

        // without a nonce, as to anything but a HELLO: none to read
        byte[] plain = ErrorMessage.PlainFor(ErrorCode.NoSession, "", 64);
        Assert.True(PacketHeader.TryRead(plain, out PacketHeader ph));
        WireReader pr = new WireReader(PlainPacket.Body(plain, ph));
        ErrorMessage.Read(pr);
        Assert.Null(ErrorMessage.NonceOf(pr));
    }
}
