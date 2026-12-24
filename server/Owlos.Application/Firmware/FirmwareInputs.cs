namespace Owlos.Application;

/// <summary>
/// A build's inputs as the builder found them (IFirmwareBuilder.Take): Key, the SHA-256 of the sources, the
/// chip, the ESP-IDF version and the screens; Version, what the firmware will call itself; Commit, the
/// sources' git commit ("" when they are not in git), and Dirty when they differ from it.
/// </summary>
public sealed record FirmwareInputs(string Key, string Version, string Commit, bool Dirty);
