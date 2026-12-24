using Owlos.Domain;

namespace Owlos.Application;

/// <summary>What a session sends of a firmware over the air: the update, the firmware's bytes, the server's key and their signature.</summary>
public sealed record FirmwareOut(FirmwareUpdate Update, byte[] Bytes, byte[] Key, byte[] Signature);
