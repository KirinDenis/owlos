using System.Net;
using System.Net.Sockets;
using Owlos.Protocol;

namespace Owlos.FakeBoard;

/// <summary>A board's own UDP socket, to the server's host and port from the setup line.</summary>
public sealed class UdpWay : IBoardWay
{
    private readonly UdpClient _udp;
    private readonly IPEndPoint _server;

    public UdpWay(IPEndPoint server)
    {
        _server = server;
        // Bound at once, to a port of the system's choosing: a socket that is not bound cannot be read (it throws).
        IPAddress any = server.AddressFamily == AddressFamily.InterNetworkV6 ? IPAddress.IPv6Any : IPAddress.Any;
        _udp = new UdpClient(new IPEndPoint(any, 0));
        if (OperatingSystem.IsWindows())
        {
            // A "port unreachable" (the server not up yet) must not break the next receive.
            const int SioUdpConnReset = -1744830452;
            _udp.Client.IOControl(SioUdpConnReset, new byte[] { 0, 0, 0, 0 }, null);
        }
    }

    public int MaxPacket => Packets.MaxPacket;

    public static async Task<UdpWay> To(string host, int port)
    {
        IPAddress[] addresses = await Dns.GetHostAddressesAsync(host);
        IPAddress address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
        return new UdpWay(new IPEndPoint(address, port));
    }

    public void Send(byte[] packet)
    {
        try
        {
            _udp.Send(packet, packet.Length, _server);
        }
        catch (SocketException)
        {
            // lost, as UDP may lose any packet
        }
        catch (ObjectDisposedException)
        {
            // the board stops
        }
    }

    public void Start(BoardClient board, CancellationToken stop)
    {
        _ = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    UdpReceiveResult r = await _udp.ReceiveAsync(stop);
                    board.Deliver(r.Buffer);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (SocketException)
                {
                    // try the next one
                }
            }
        }, CancellationToken.None);
    }

    public void Dispose() => _udp.Dispose();
}
