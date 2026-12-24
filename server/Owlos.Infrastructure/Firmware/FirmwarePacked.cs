namespace Owlos.Infrastructure;

/// <summary>A build copied for the panel (FirmwarePacker): its parts, their bytes, the version in its manifest.</summary>
public sealed record FirmwarePacked(int Parts, long Bytes, string Version);
