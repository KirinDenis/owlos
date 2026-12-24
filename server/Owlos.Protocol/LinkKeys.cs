namespace Owlos.Protocol;

/// <summary>A session's keys: the controller seals with BoardToServer, the server with ServerToBoard.</summary>
public sealed record LinkKeys(byte[] BoardToServer, byte[] ServerToBoard);
