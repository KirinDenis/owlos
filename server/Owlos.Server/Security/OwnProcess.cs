using System.Runtime.InteropServices;

namespace Owlos.Server.Security;

/// <summary>
/// On Linux the server keeps its environment and its memory to itself (README.md 8): made not dumpable at its start, its
/// /proc/{pid}/environ and mem are root's, so no process of its own account - a firmware build is one - reads its
/// secrets there, and no core dump holds them. The .NET diagnostics socket is the other way in, closed only from outside:
/// DOTNET_EnableDiagnostics=0 in the server's service; the start report says when it is open and builds run.
/// </summary>
internal static class OwnProcess
{
    private const int PrSetDumpable = 4;

    /// <summary>Why it could not be kept to itself; null when it is, or off Linux.</summary>
    public static string? Problem { get; private set; }

    [DllImport("libc", EntryPoint = "prctl", SetLastError = true)]
    private static extern int Prctl(int option, nuint arg2, nuint arg3, nuint arg4, nuint arg5);

    public static void KeepToItself()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        try
        {
            if (Prctl(PrSetDumpable, 0, 0, 0, 0) != 0)
            {
                Problem = $"prctl answered error {Marshal.GetLastPInvokeError()}";
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            Problem = e.Message;
        }
    }

    /// <summary>Whether the .NET diagnostics socket is open: on Linux, unless DOTNET_EnableDiagnostics (or its IPC part) is 0.</summary>
    public static bool DiagnosticsOpen()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        foreach (string name in new[] { "DOTNET_EnableDiagnostics", "COMPlus_EnableDiagnostics", "DOTNET_EnableDiagnostics_IPC" })
        {
            if (Environment.GetEnvironmentVariable(name) == "0")
            {
                return false;
            }
        }

        return true;
    }
}
