namespace Owlos.Protocol;

/// <summary>What a packet is (docs/PROTOCOL.md 5). The numbers ViewOwl has are ViewOwl's.</summary>
public enum PacketType : byte
{
    Hello = 1,
    Welcome = 2,
    Data = 4,
    Start = 5,
    Ack = 8,
    Done = 16,
    Error = 32,
    Ping = 64,
    Declare = 65,
    Report = 66,
    Set = 67,
    Forward = 68,
    Config = 128,
}
