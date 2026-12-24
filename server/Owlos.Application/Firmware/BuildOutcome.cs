namespace Owlos.Application;

/// <summary>How a build went (IFirmwareBuilder.Build): Size, the app's bytes, when it came right; Error, a line, when not.</summary>
public sealed record BuildOutcome(bool Ok, long Size, string Error)
{
    public static BuildOutcome Built(long size) => new(true, size, "");

    public static BuildOutcome Failed(string error) => new(false, 0, error);
}
