using Owlos.Protocol;

namespace Owlos.Tests;

// docs/PROTOCOL.md 7: a message's four sends, and a transfer's Go-Back-N window with packets lost.

public class DeliveryTests
{
    private static readonly DateTimeOffset T0 = new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_message_is_sent_four_times_then_lost_and_any_send_may_be_acked()
    {
        Outbox o = new Outbox();
        o.Put(PacketType.Report, new byte[] { 0 });
        Assert.Throws<InvalidOperationException>(() => o.Put(PacketType.Ping, new byte[] { 0 }));
        o.Sent(10, T0);
        Assert.False(o.DueAgain(T0.AddMilliseconds(499)));
        Assert.True(o.DueAgain(T0.AddMilliseconds(500)));
        o.Sent(11, T0.AddMilliseconds(500));
        Assert.True(o.DueAgain(T0.AddMilliseconds(1500)));
        o.Sent(12, T0.AddMilliseconds(1500));
        Assert.True(o.DueAgain(T0.AddMilliseconds(3500)));
        o.Sent(13, T0.AddMilliseconds(3500));
        Assert.False(o.DueAgain(T0.AddSeconds(60)));                            // four sends are all
        Assert.False(o.Lost(T0.AddMilliseconds(7499)));
        Assert.True(o.Lost(T0.AddMilliseconds(7500)));
        Assert.False(o.Acked(99));                                              // an ACK of something else
        Assert.True(o.Acked(11));                                               // the second send's ACK came late
        Assert.False(o.Busy);
    }

    [Fact]
    public void A_transfer_gets_through_a_link_that_loses_packets()
    {
        byte[] bytes = new byte[50_000];
        new Random(3).NextBytes(bytes);
        TransferSender sender = new TransferSender(1, TransferKind.Frame, 0, bytes, 1366);
        TransferReceiver receiver = new TransferReceiver(sender.Start());
        Random loss = new Random(11);
        DateTimeOffset now = T0;
        int guard = 0;
        while (!sender.AllIn && !sender.Failed && guard < 10_000)
        {
            guard++;
            foreach (int index in sender.ToSend(now))
            {
                if (loss.Next(100) < 10)
                {
                    continue;                                                   // the DATA is lost
                }

                ushort next = receiver.Take(sender.Data(index));
                if (loss.Next(100) < 10)
                {
                    continue;                                                   // its ACK is lost
                }

                sender.Acked(next);
            }

            now = now.AddMilliseconds(100);
        }

        Assert.True(sender.AllIn);
        Assert.True(sender.Retries > 0);
        Assert.Equal(DoneResult.Kept, receiver.Finish(out byte[] got));
        Assert.Equal(bytes, got);
    }

    [Fact]
    public void A_transfer_to_nobody_fails_after_four_sends_of_a_chunk()
    {
        TransferSender sender = new TransferSender(2, TransferKind.Wiring, 0, new byte[3000], 1000);
        DateTimeOffset now = T0;
        int sent = 0;
        while (!sender.Failed && sent < 100)
        {
            sent += sender.ToSend(now).Count;
            now = sender.NextDue ?? now.AddSeconds(1);
        }

        Assert.True(sender.Failed);
        Assert.Equal(3 * Packets.ChunkSends, sent);                             // the window resent from the first chunk each time
        Assert.Null(sender.NextDue);
    }

    [Fact]
    public void A_receiver_keeps_only_the_chunk_it_expects_and_the_crc_decides()
    {
        byte[] bytes = Enumerable.Range(0, 2500).Select(i => (byte)i).ToArray();
        TransferSender sender = new TransferSender(4, TransferKind.Wiring, 0, bytes, 1000);
        TransferReceiver receiver = new TransferReceiver(sender.Start());
        Assert.Equal(0, receiver.Take(sender.Data(1)));                         // ahead of order: dropped
        Assert.Equal(1, receiver.Take(sender.Data(0)));
        Assert.Equal(1, receiver.Take(sender.Data(0)));                         // twice: once
        Assert.Equal(2, receiver.Take(sender.Data(1)));
        Assert.Equal(DoneResult.CrcMismatch, receiver.Finish(out _));           // not all in yet
        DataMessage last = sender.Data(2);
        Assert.Equal(2, receiver.Take(new DataMessage(5, 2, last.Bytes)));      // another transfer's
        Assert.Equal(3, receiver.Take(last));
        Assert.Equal(DoneResult.Kept, receiver.Finish(out byte[] got));
        Assert.Equal(bytes, got);
        TransferReceiver liar = new TransferReceiver(sender.Start() with { Crc = 1 });
        for (int i = 0; i < 3; i++)
        {
            liar.Take(sender.Data(i));
        }

        Assert.Equal(DoneResult.CrcMismatch, liar.Finish(out _));
    }
}
