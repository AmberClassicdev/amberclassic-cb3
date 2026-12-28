using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Amberline.Beta2009;

/// <summary>What a long work says of itself, from 0 to 1 and in words.</summary>
internal sealed class InstallProgress { public volatile string Text = ""; public double Done { get; set; } }

/// <summary>Windows' own dialogs: a question with large buttons, a progress bar. Nothing else to draw or to install.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe class Dialogs
{
    /// <summary>A button: its first line is large, the rest explains it.</summary>
    public sealed record Choice(string Text, string? More = null);

    private const string Title = "Beta 2009";
    private const int Cancel = 2, FirstButton = 100, Continue = 0, KeepOpen = 1;
    private const int AllowCancel = 0x8, LargeButtons = 0x10, ProgressBar = 0x200, MovingBar = 0x400, Timer = 0x800, FitToText = 0x1000000;
    private const uint Created = 0, ButtonClicked = 2, TimerTick = 4;
    private const uint ClickButton = 0x0400 + 102, SetProgress = 0x0400 + 106, MoveBar = 0x0400 + 107, SetText = 0x0400 + 108;
    private const int CancelButton = 0x8, CloseButton = 0x20;
    private static readonly nint WarningIcon = 0xFFFF, InformationIcon = 0xFFFD;

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Button { public int Id; public char* Text; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Config
    {
        public uint Size; public nint Parent, Instance; public int Flags, CommonButtons; public char* WindowTitle; public nint MainIcon; public char* Heading, Content;
        public uint ButtonCount; public Button* Buttons; public int DefaultButton; public uint RadioCount; public nint Radios; public int DefaultRadio;
        public char* Verification, Expanded, ExpandedLabel, CollapsedLabel; public nint FooterIcon; public char* Footer;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint, int> Callback; public nint CallbackData; public uint Width;
    }

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern int TaskDialogIndirect(Config* config, int* button, int* radio, int* verification);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint SendMessageW(nint window, uint message, nint first, nint second);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetForegroundWindow(nint window);

    /// <summary>The number of the button chosen, or -1 when the dialog was closed.</summary>
    public static int Ask(string heading, string text, params Choice[] choices) => OnWindowsThread(() => Show(heading, text, choices, 0, CancelButton, 0, null));

    /// <summary>True for the button that tries again.</summary>
    public static bool AskTryAgain(string heading, string text) => OnWindowsThread(() => Show(heading, text, [new("Try again")], WarningIcon, CancelButton, 0, null)) == 0;

    public static void Tell(string heading, string text) => OnWindowsThread(() => Show(heading, text, [], InformationIcon, CloseButton, 0, null));

    private sealed class Running(Task work, InstallProgress progress, CancellationTokenSource stop, bool isEndless)
    {
        public bool IsEndless => isEndless;
        public Task Work => work;
        public string Shown = "";
        public void Tick(nint window)
        {
            if (work.IsCompleted) { SendMessageW(window, ClickButton, Cancel, 0); return; }
            if (!isEndless) SendMessageW(window, SetProgress, (nint)Math.Clamp(progress.Done * 100, 0, 100), 0);
            if (!stop.IsCancellationRequested) Say(window, progress.Text);
        }
        public void Say(nint window, string text)
        {
            if (text == Shown) return;
            Shown = text;
            fixed (char* first = text) SendMessageW(window, SetText, 0, (nint)first);
        }
        /// <summary>The first click asks the work to stop; the dialog closes when it has.</summary>
        public int Click(nint window)
        {
            if (work.IsCompleted) return Continue;
            stop.Cancel();
            Say(window, "Cancelling...");
            return KeepOpen;
        }
    }

    [ThreadStatic] private static Running? running;

    /// <summary>Does a long work behind a progress bar, and throws what it threw; OperationCanceledException when the player stopped it.</summary>
    /// <param name="isEndless">The bar only moves: nobody knows how long it takes.</param>
    public static T Run<T>(string heading, Func<InstallProgress, CancellationToken, T> work, bool isEndless = false) => OnWindowsThread(() =>
    {
        using var stop = new CancellationTokenSource();
        var progress = new InstallProgress { Text = "Getting ready..." };
        var task = Task.Run(() => work(progress, stop.Token));
        running = new Running(task, progress, stop, isEndless);
        try { Show(heading, progress.Text + "\n", [], 0, CancelButton, (isEndless ? MovingBar : ProgressBar) | Timer, &OnEvent); }
        catch { stop.Cancel(); throw; }
        finally { running = null; }
        return task.GetAwaiter().GetResult();
    });

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int OnEvent(nint window, uint message, nint first, nint second, nint data)
    {
        // An exception cannot cross Windows.
        try
        {
            if (message == Created)
            {
                SetForegroundWindow(window);
                if (running is { IsEndless: true }) SendMessageW(window, MoveBar, 1, 0);
            }
            else if (message == TimerTick) running?.Tick(window);
            else if (message == ButtonClicked) return running?.Click(window) ?? Continue;
        }
        catch (Exception error) { Log.Write("install", $"dialog: {error.Message}"); }
        return Continue;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static int OnQuestion(nint window, uint message, nint first, nint second, nint data)
    {
        if (message == Created) SetForegroundWindow(window);
        return Continue;
    }

    private static int Show(string heading, string text, Choice[] choices, nint icon, int commonButtons, int flags, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint, int> callback)
    {
        var texts = choices.Select(c => Marshal.StringToHGlobalUni(c.More is null ? c.Text : c.Text + "\n" + c.More)).ToArray();
        try
        {
            var buttons = stackalloc Button[choices.Length + 1];
            for (var i = 0; i < choices.Length; i++) buttons[i] = new() { Id = FirstButton + i, Text = (char*)texts[i] };
            fixed (char* title = Title, top = heading, body = text)
            {
                var config = new Config
                {
                    Size = (uint)sizeof(Config), Flags = flags | AllowCancel | FitToText | (choices.Length > 0 ? LargeButtons : 0), CommonButtons = commonButtons, WindowTitle = title, MainIcon = icon,
                    Heading = top, Content = body, ButtonCount = (uint)choices.Length, Buttons = choices.Length > 0 ? buttons : null, Callback = callback is null ? &OnQuestion : callback, Width = 0,
                };
                int pressed;
                Marshal.ThrowExceptionForHR(TaskDialogIndirect(&config, &pressed, null, null));
                return pressed >= FirstButton ? pressed - FirstButton : -1;
            }
        }
        finally { foreach (var made in texts) Marshal.FreeHGlobal(made); }
    }

    /// <summary>The dialogs need a thread of the kind old Windows programs had.</summary>
    internal static T OnWindowsThread<T>(Func<T> show)
    {
        T answer = default!;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() => { try { answer = show(); } catch (Exception error) { failed = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error); } }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failed?.Throw();
        return answer;
    }
}
