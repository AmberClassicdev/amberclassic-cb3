using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Amberline.Beta2009;

/// <summary>The window where a player chooses the keys of the game: one button for each action, which takes the next key pressed.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class KeysWindow
{
    private const string Title = "Beta 2009 - Keys", ClassName = "Beta2009Keys";
    private const int FirstKey = 100, Original = 10, DAndF = 11, DAndFAzerty = 12, Save = 13, Cancel = 2; // 2 is what Esc presses in a window
    private const int Column = 270, Row = 28, Edge = 16, NameWidth = 150, KeyWidth = 96, Top = 104, Width = 3 * Column + 2 * Edge - 24, Height = 566;
    private const uint KeyDown = 0x0100, SystemKeyDown = 0x0104, Command = 0x0111, Destroy = 0x0002, SetFont = 0x0030, MouseDown = 0x0201;
    private const uint Child = 0x50000000, TabStop = 0x00010000, Framed = 0x00CA0000;

    private static readonly Dictionary<int, nint> buttons = [];
    private static Dictionary<string, int> keys = [];
    private static nint window, message, font, bold;
    private static int waiting = -1;
    private static bool isSaved;

    /// <summary>The program was started for this window only. The game that this launcher starts gets the keys at once, the others at their next start.</summary>
    public static int Run()
    {
        if (FindWindowW(ClassName, null) is var other and not 0) { SetForegroundWindow(other); return 0; }
        Log.ToFile(Path.Combine(AppContext.BaseDirectory, "keys.log"));
        try
        {
            if (!Dialogs.OnWindowsThread(() => Show(GameKeys.Read(GameKeys.DefaultStore) ?? []))) return 0;
            GameKeys.Write(GameKeys.DefaultStore, keys);
            var client = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Client"));
            if (LobbySettings.IsOurs(client)) GameKeys.Put(client);
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Write("keys", error.Message);
            Dialogs.Tell("The keys cannot be saved", error.Message);
            return 1;
        }
    }

    /// <summary>What is written on a key of this keyboard.</summary>
    internal static string NameOf(int key)
    {
        var name = GameKeys.NameOf(key);
        if (name.Length != 1 || key == 0x37) return name; // the * of the number pad is the same everywhere
        var code = MapVirtualKeyW((uint)key, 3);
        if (code is >= '0' and <= '9' or >= 'A' and <= 'Z') return ((char)code).ToString();
        var letter = (char)(MapVirtualKeyW(code, 2) & 0x7FFF);
        return letter > ' ' ? char.ToUpperInvariant(letter).ToString() : name;
    }

    private static bool Show(Dictionary<string, int> changes)
    {
        keys = GameKeys.With(changes);
        var instance = GetModuleHandleW(null);
        fixed (char* name = ClassName)
        {
            var kind = new WindowClass { Size = (uint)sizeof(WindowClass), Procedure = &OnMessage, Instance = instance, Cursor = LoadCursorW(0, 32512), Background = 16, Name = name };
            RegisterClassExW(&kind);
        }
        var dpi = (int)GetDpiForSystem();
        int Scaled(int size) => size * dpi / 96;
        font = CreateFontW(-Scaled(12), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        bold = CreateFontW(-Scaled(12), 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
        var frame = new Rectangle { Right = Scaled(Width), Bottom = Scaled(Height) };
        AdjustWindowRectExForDpi(&frame, Framed, 0, 0, (uint)dpi);
        var (width, height) = (frame.Right - frame.Left, frame.Bottom - frame.Top);
        window = CreateWindowExW(0, ClassName, Title, Framed, Math.Max(0, (GetSystemMetrics(0) - width) / 2), Math.Max(0, (GetSystemMetrics(1) - height) / 2), width, height, 0, 0, instance, 0);
        if (window == 0) throw new IOException("The window cannot be opened.");

        nint Add(string kind, string text, int x, int y, int w, int h, int id, bool isBold = false)
        {
            var made = CreateWindowExW(0, kind, text, Child | (kind == "BUTTON" ? TabStop : 0), Scaled(x), Scaled(y), Scaled(w), Scaled(h), window, id, instance, 0);
            SendMessageW(made, SetFont, isBold ? bold : font, 0);
            return made;
        }

        Add("STATIC", "Click a key below, then press the new one. The next game that starts uses it.", Edge, 14, Width - 2 * Edge, 20, 0);
        Add("STATIC", "Ready layouts:", Edge, 50, 100, 20, 0);
        Add("BUTTON", "Keys of 2009 (reset)", Edge + 100, 44, 170, 28, Original);
        Add("BUTTON", "D and F for summoner spells, QWERTY", Edge + 278, 44, 236, 28, DAndF);
        Add("BUTTON", "D and F for summoner spells, AZERTY", Edge + 522, 44, 236, 28, DAndFAzerty);
        string[][] columns = [["Spells", "Summoner spells", "Orders"], ["Items", "Display"], ["Windows", "Camera"]];
        for (var column = 0; column < columns.Length; column++)
        {
            var (x, y) = (Edge + column * Column, Top - 8);
            foreach (var group in columns[column])
            {
                Add("STATIC", group, x, y + 6, Column - 24, 20, 0, true);
                y += Row;
                for (var i = 0; i < GameKeys.All.Length; i++)
                {
                    if (GameKeys.All[i].Group != group) continue;
                    Add("STATIC", GameKeys.All[i].Name, x, y + 5, NameWidth, 20, 0);
                    buttons[i] = Add("BUTTON", "", x + NameWidth, y, KeyWidth, 25, FirstKey + i);
                    y += Row;
                }
            }
        }
        Add("STATIC", "Alt and the key of a spell raise its level. The chat stays on Enter.", Edge, Height - 92, Width - 2 * Edge, 20, 0);
        message = Add("STATIC", "", Edge, Height - 68, Width - 2 * Edge - 210, 54, 0, true);
        Add("BUTTON", "Save", Width - Edge - 196, Height - 46, 94, 30, Save);
        Add("BUTTON", "Cancel", Width - Edge - 94, Height - 46, 94, 30, Cancel);
        Refresh();
        ShowWindow(window, 5);
        SetForegroundWindow(window);

        Message next;
        while (GetMessageW(&next, 0, 0, 0) > 0)
        {
            if (waiting >= 0 && next.Kind is (KeyDown or SystemKeyDown)) { Take(next.Second); continue; }
            if (waiting >= 0 && next.Kind == MouseDown) { waiting = -1; Refresh(); }
            if (IsDialogMessageW(window, &next) != 0) continue;
            TranslateMessage(&next);
            DispatchMessageW(&next);
        }
        return isSaved;
    }

    /// <summary>The key that was pressed for the action that waits. Its place is in the second value of the message; the keys added after the first PCs have a mark there.</summary>
    private static void Take(nint second)
    {
        var place = (int)(second >> 16) & 0xFF;
        var key = place | ((second & 1 << 24) != 0 ? 0x80 : 0);
        if (place is 0x1D or 0x2A or 0x36 or 0x38) return; // Ctrl, Shift and Alt, on their way to another key perhaps
        var item = GameKeys.All[waiting];
        if (key == 0x01) { waiting = -1; Refresh(); return; }
        if (!GameKeys.CanBeUsed(key))
        {
            Say(GameKeys.Taken.TryGetValue(key, out var use) ? $"The game keeps this key for {use}. Press another one, or Esc to leave it." : "The game of 2009 does not understand this key. Press another one, or Esc to leave it.");
            return;
        }
        keys[item.Id] = key;
        waiting = -1;
        Refresh();
    }

    private static void Refresh()
    {
        var twice = GameKeys.UsedTwice(keys);
        foreach (var (i, button) in buttons)
        {
            var id = GameKeys.All[i].Id;
            SetWindowTextW(button, i == waiting ? "Press a key" : (NameOf(keys[id]) + (twice.ContainsKey(id) ? "  (twice)" : "")).Replace("&", "&&"));
        }
        Say(twice.Count == 0 ? "" : $"Used twice: {string.Join(", ", GameKeys.All.Where(i => twice.ContainsKey(i.Id)).GroupBy(i => keys[i.Id]).Select(g => $"{NameOf(g.Key)} for {string.Join(" and ", g.Select(i => i.Name))}"))}. The game would do both.");
    }

    private static void Say(string text) => SetWindowTextW(message, text.Replace("&", "&&"));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint OnMessage(nint target, uint kind, nint first, nint second)
    {
        if (kind == Destroy) { PostQuitMessage(0); return 0; }
        if (kind != Command || target != window || first >> 16 != 0) return DefWindowProcW(target, kind, first, second);
        switch ((int)first & 0xFFFF)
        {
            case Save: isSaved = true; DestroyWindow(window); break;
            case Cancel: DestroyWindow(window); break;
            case Original: Use(new Dictionary<string, int>()); break;
            case DAndF: Use(GameKeys.DAndF); break;
            case DAndFAzerty: Use(GameKeys.DAndFAzerty); break;
            case >= FirstKey and var id: waiting = id - FirstKey; Refresh(); SetFocus(window); break;
        }
        return 0;

        static void Use(IReadOnlyDictionary<string, int> layout) { waiting = -1; keys = GameKeys.With(layout); Refresh(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> Procedure; public int ExtraClass, ExtraWindow;
        public nint Instance, Icon, Cursor, Background; public char* Menu, Name; public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rectangle { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Message { public nint Window; public uint Kind; public nint First, Second; public uint Time; public int X, Y; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint GetModuleHandleW(string? name);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint output, uint clip, uint quality, uint pitch, string face);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint CreateWindowExW(uint extended, string kind, string text, uint style, int x, int y, int width, int height, nint parent, nint id, nint instance, nint data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern nint FindWindowW(string kind, string? text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int SetWindowTextW(nint window, string text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern ushort RegisterClassExW(WindowClass* kind);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint LoadCursorW(nint instance, nint name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int AdjustWindowRectExForDpi(Rectangle* inside, uint style, int hasMenu, uint extended, uint dpi);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetSystemMetrics(int which);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int ShowWindow(nint window, int how);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int DestroyWindow(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int SetForegroundWindow(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetFocus(nint window);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint window, uint message, nint first, nint second);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint window, uint message, nint first, nint second);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetMessageW(Message* message, nint window, uint first, uint last);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int IsDialogMessageW(nint window, Message* message);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int TranslateMessage(Message* message);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DispatchMessageW(Message* message);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint MapVirtualKeyW(uint code, uint how);
}
