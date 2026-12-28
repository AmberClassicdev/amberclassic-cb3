using System.Runtime.InteropServices;

namespace Amberline.Beta2009;

/// <summary>
/// Windows closes the lobby client and the game when this program ends, however it ends. Without it, a program stopped by force
/// leaves the lobby client running without a window, and the next start finds it in the way.
/// </summary>
internal static partial class Tether
{
    private const int ExtendedLimits = 9, LimitsSize64 = 144, FlagsAt = 16, KillOnClose = 0x2000;

    /// <summary>The programs started from now on belong to the same job. Its handle stays open until the end of this one.</summary>
    public static void HoldChildren()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;
        var job = CreateJobObjectW(0, 0);
        var limits = new byte[LimitsSize64];
        BitConverter.TryWriteBytes(limits.AsSpan(FlagsAt), KillOnClose);
        if (job == 0 || !SetInformationJobObject(job, ExtendedLimits, limits, limits.Length) || !AssignProcessToJobObject(job, GetCurrentProcess()))
            Log.Write("start", $"the client may stay open if this program is stopped by force (error {Marshal.GetLastPInvokeError()})");
    }

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial nint CreateJobObjectW(nint attributes, nint name);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint job, int kind, byte[] information, int length);

    [LibraryImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, nint process);

    [LibraryImport("kernel32")]
    private static partial nint GetCurrentProcess();
}
