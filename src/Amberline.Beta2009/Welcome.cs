namespace Amberline.Beta2009;

/// <summary>What a player sees before the menu opens, when the game is on somebody's server. The 2009 client has no page to make an account.</summary>
internal static class Welcome
{
    public enum Choice { Play, ComeBack, Leave }

    /// <summary>Leave when the player closed the window instead of playing.</summary>
    public static async Task<Choice> Run(ServerCard server, Tunnel tunnel, bool canComeBack)
    {
        while (true)
        {
            Console.WriteLine();
            Console.WriteLine($"Beta 2009, server {server.Address}");
            if (canComeBack) Console.WriteLine("  Your game is going on without you.");
            Console.WriteLine(canComeBack ? "  Enter: go back to the game" : "  Enter: play");
            if (canComeBack) Console.WriteLine("  0 then Enter: open the menu without going back");
            Console.WriteLine("  1 then Enter: create an account");
            Console.WriteLine("  2 then Enter: change your password");
            if (Console.ReadLine()?.Trim() is not { } choice) return Choice.Leave;
            if (choice == "1")
            {
                var login = Ask("Username, to log in (3 to 24 letters without accents, digits or _): ");
                var name = Ask("Summoner name, what others see (Enter: the same): ");
                var password = AskSecret($"Password (at least {AccountStore.MinPassword} characters): ");
                if (AskSecret("Once more: ") != password) { Console.WriteLine("The two are not the same."); continue; }
                Console.WriteLine((await tunnel.Register(login, password, null, Ask("Invitation code (Enter if the server does not ask for one): "), name)).Text);
            }
            else if (choice == "2")
            {
                var login = Ask("Username: ");
                var (password, wanted) = (AskSecret("Current password: "), AskSecret("New password: "));
                if (AskSecret("Once more: ") != wanted) { Console.WriteLine("The two are not the same."); continue; }
                Console.WriteLine((await tunnel.Register(login, password, wanted, null)).Text);
            }
            else return canComeBack && choice != "0" ? Choice.ComeBack : Choice.Play;
        }
    }

    private static string Ask(string question)
    {
        Console.Write(question);
        return Console.ReadLine()?.Trim() ?? "";
    }

    private static string AskSecret(string question)
    {
        if (Console.IsInputRedirected) return Ask(question);
        Console.Write(question);
        var typed = new System.Text.StringBuilder();
        while (Console.ReadKey(intercept: true) is var key && key.Key != ConsoleKey.Enter)
        {
            if (key.Key == ConsoleKey.Backspace) { if (typed.Length > 0) { typed.Length--; Console.Write("\b \b"); } }
            else if (!char.IsControl(key.KeyChar)) { typed.Append(key.KeyChar); Console.Write('*'); }
        }
        Console.WriteLine();
        return typed.ToString();
    }
}
