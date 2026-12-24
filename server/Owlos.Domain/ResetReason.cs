namespace Owlos.Domain;

/// <summary>
/// Why a controller last restarted: ESP-IDF's esp_reset_reason_t, the byte in
/// its HELLO (docs/PROTOCOL.md 5), as a word. A fault is a restart the
/// controller did not choose: a crash, a watchdog, a brownout.
/// </summary>
public static class ResetReason
{
    public const string Unknown = "unknown";
    public const string PowerOn = "power_on";
    public const string ResetPin = "reset_pin";
    public const string Software = "software";
    public const string Panic = "panic";
    public const string InterruptWatchdog = "interrupt_watchdog";
    public const string TaskWatchdog = "task_watchdog";
    public const string Watchdog = "watchdog";
    public const string DeepSleep = "deep_sleep";
    public const string Brownout = "brownout";
    public const string Sdio = "sdio";
    public const string Usb = "usb";
    public const string Jtag = "jtag";
    public const string Efuse = "efuse";
    public const string PowerGlitch = "power_glitch";
    public const string CpuLockup = "cpu_lockup";

    /// <summary>The words by esp_reset_reason_t's numbers, 0 to 15.</summary>
    private static readonly string[] ByCode =
    {
        Unknown, PowerOn, ResetPin, Software, Panic, InterruptWatchdog, TaskWatchdog, Watchdog,
        DeepSleep, Brownout, Sdio, Usb, Jtag, Efuse, PowerGlitch, CpuLockup,
    };

    public static string Of(int code) => code >= 0 && code < ByCode.Length ? ByCode[code] : Unknown;

    public static bool IsFault(string reason) =>
        reason is Panic or InterruptWatchdog or TaskWatchdog or Watchdog or Brownout or PowerGlitch or CpuLockup;
}
