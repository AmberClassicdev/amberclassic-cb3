using System.Runtime.InteropServices;

namespace Amberline.Beta2009;

/// <summary>The main screen of a player's computer.</summary>
internal static partial class Screen
{
    private const int CurrentMode = -1, SizeOfMode = 220, SizeAt = 68, WidthAt = 172, HeightAt = 176, MaxModes = 1000;

    /// <summary>Seen at 2560: a line of text that the game keeps out of sight ("Ability Power 555555555") shows at the top. Not at 1920.</summary>
    private const int WidestForTheGame = 1920;

    /// <summary>The size to play at on this computer; null when it cannot be told or is too small for the game.</summary>
    public static (int Width, int Height)? SizeForTheGame() =>
        !OperatingSystem.IsWindows() || Mode(CurrentMode) is not { } now ? null : Fit(now, Enumerable.Range(0, MaxModes).Select(Mode).TakeWhile(m => m is not null).Select(m => m!.Value));

    /// <summary>What the screen shows now, or on a wider one the largest mode of the same shape that suits the game; without one, what it shows now.</summary>
    internal static (int Width, int Height)? Fit((int Width, int Height) now, IEnumerable<(int Width, int Height)> modes)
    {
        if (now.Width < 1024 || now.Height < 768 || now.Width < now.Height) return null;
        if (now.Width <= WidestForTheGame) return now;
        return modes.Where(m => m.Width is >= 1024 and <= WidestForTheGame && m.Height >= 768 && Math.Abs((double)m.Width / m.Height - (double)now.Width / now.Height) < 0.01)
            .OrderByDescending(m => m.Width).Append(now).First();
    }

    /// <summary>In real pixels, whatever the zoom of Windows.</summary>
    private static (int Width, int Height)? Mode(int number)
    {
        var mode = new byte[SizeOfMode]; // DEVMODEW
        BitConverter.TryWriteBytes(mode.AsSpan(SizeAt), (short)SizeOfMode);
        return EnumDisplaySettings(null, number, mode) ? (BitConverter.ToInt32(mode, WidthAt), BitConverter.ToInt32(mode, HeightAt)) : null;
    }

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettings(string? device, int number, [In, Out] byte[] mode);
}
