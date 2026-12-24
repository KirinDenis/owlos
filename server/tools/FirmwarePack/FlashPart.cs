namespace Owlos.FirmwarePack;

/// <summary>One file of a build and the flash address it is written at.</summary>
public sealed record FlashPart(long Offset, string Path);
