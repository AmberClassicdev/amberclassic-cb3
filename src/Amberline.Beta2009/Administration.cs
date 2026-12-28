using System.Security.Cryptography;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// What whoever runs the server can do, as commands or from a menu. All of it works while the server runs: it reads an account again at each
/// login and every few seconds for those who are connected, and the settings at each sign-up. Only a return to a backup needs it stopped.
/// </summary>
internal static class Administration
{
    /// <summary>Does what the command line asks, or returns null when it asks for the server itself.</summary>
    public static int? Run(string folder, string[] args)
    {
        foreach (var argument in args)
        {
            var (name, value) = argument.Split('=', 2) is [var left, var right] ? (left, right) : (argument, "");
            switch (name)
            {
                case "--gerer": Menu(folder); return 0;
                case "--comptes": return Say(List(folder));
                case "--nouveau-mot-de-passe": return Say(NewPassword(folder, value));
                case "--bannir": return Say(Ban(folder, value, true));
                case "--debannir": return Say(Ban(folder, value, false));
                case "--supprimer": return Say(Delete(folder, value));
                case "--inscriptions": return Say(value is "oui" or "non" ? Change(folder, s => s with { SignUps = value == "oui" }) : (false, "Écris --inscriptions=oui ou --inscriptions=non."));
                case "--code": return Say(Change(folder, s => s with { InvitationCode = value.Trim() }));
                case "--annonce": return Say(Announce(folder, value));
                case "--sauvegarder": return Say(Save(folder, value));
                case "--restaurer": return Say(Restore(folder, value));
                case "--voir-historiques": return Say(ReturnResults(folder, value, write: false));
                case "--remettre-historiques": return Say(ReturnResults(folder, value, write: true));
            }
        }
        return null;
    }

    private static int Say((bool Ok, string Text) answer)
    {
        Console.WriteLine(answer.Text);
        return answer.Ok ? 0 : 1;
    }

    private static AccountStore Accounts(string folder) => new(Online.AccountsFolder(folder));

    private static (bool, string) With(string folder, string name, Func<AccountStore, Account, string?> action)
    {
        var accounts = Accounts(folder);
        return (accounts.FindLogin(name) ?? accounts.Find(name)) is not { } account ? (false, "Compte introuvable.")
            : action(accounts, account) is { } done ? (true, done) : (false, "Le compte n'a pas pu être changé.");
    }

    private static string Told(Account account) => $"{account.Login} (nom d'invocateur : {account.Name})";

    private static (bool, string) List(string folder)
    {
        var accounts = Accounts(folder);
        return (true, accounts.Count == 0 ? "Aucun compte." : string.Join(Environment.NewLine, accounts.All.Select(a => $"{a.Id}\t{a.Login}\t{a.Name}{(accounts.IsBanned(a) ? "\tbanni" : "")}")));
    }

    // Made here rather than chosen: the player changes it afterwards.
    private static (bool, string) NewPassword(string folder, string name) => With(folder, name, (accounts, account) =>
    {
        var password = string.Concat(Enumerable.Range(0, 12).Select(_ => "abcdefghjkmnpqrstuvwxyz23456789"[RandomNumberGenerator.GetInt32(31)]));
        return accounts.SetPassword(account, password) ? $"Nouveau mot de passe de {Told(account)} : {password}" : null;
    });

    private static (bool, string) Ban(string folder, string name, bool banned) => With(folder, name, (accounts, account) =>
        !accounts.SetBanned(account, banned) ? null : banned ? $"{Told(account)} ne peut plus se connecter. S'il est dans le menu, il en sort dans les secondes qui viennent ; une partie en cours continue." : $"{Told(account)} peut de nouveau se connecter.");

    private static (bool, string) Delete(string folder, string name) => With(folder, name, (accounts, account) => accounts.Delete(account) ? $"{Told(account)} est supprimé." : null);

    private static (bool, string) Change(string folder, Func<Online.Settings, Online.Settings> change)
    {
        try
        {
            var settings = change(Online.Read(folder));
            Online.Write(folder, settings);
            return (true, State(settings));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return (false, $"Réglages non changés : {error.Message}"); }
    }

    private static string State(Online.Settings settings) => !settings.SignUps ? "Inscriptions fermées."
        : settings.InvitationCode.Length > 0 ? $"Inscriptions ouvertes avec le code : {settings.InvitationCode}" : "Inscriptions ouvertes à tous, sans code.";

    public const string NoticeFile = "annonce.txt";

    private static (bool, string) Announce(string folder, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (false, "Annonce vide : rien n'est envoyé.");
        try { AccountStore.WriteWhole(Path.Combine(folder, NoticeFile), System.Text.Encoding.UTF8.GetBytes(text.Trim())); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (false, $"Annonce ratée : {error.Message}"); }
        return (true, "Si le serveur tourne, l'annonce s'affiche dans quelques secondes chez les joueurs qui sont dans le menu.");
    }

    private static (bool, string) Save(string folder, string to)
    {
        try { return (true, "Sauvegarde : " + Backup.Make(folder, Path.Combine(to.Length > 0 ? Path.GetFullPath(to) : Backup.FolderOf(folder), $"beta-2009-{Backup.Now()}.zip"))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (false, $"Sauvegarde ratée : {error.Message}"); }
    }

    private static (bool, string) Restore(string folder, string from)
    {
        if (!File.Exists(from)) return (false, "Archive introuvable.");
        try
        {
            using var alone = new FileStream(Path.Combine(folder, "en-marche"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return (true, $"Comptes revenus à l'état de {Path.GetFileName(from)}. L'état d'avant est gardé dans {Backup.Restore(folder, Path.GetFullPath(from))}.");
        }
        catch (InvalidDataException error) { return (false, $"Archive refusée : {error.Message}"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (false, $"Rien n'est changé si le serveur tourne : arrête-le d'abord. ({error.Message})"); }
    }

    // Two copies put back in the same second must not leave one backup.
    private static string Free(string path) => Enumerable.Range(1, 1000).Select(i => i == 1 ? path + ".zip" : $"{path}-{i}.zip").First(p => !File.Exists(p));

    /// <summary>Only the results of the players, out of a backup or a copy of the folder of the accounts, without losing the games played since.</summary>
    private static (bool, string) ReturnResults(string folder, string from, bool write)
    {
        try
        {
            using var alone = new FileStream(Path.Combine(folder, "en-marche"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            var copies = Backup.AccountsIn(from);
            var (told, changed) = AccountStore.ReturnResults(Online.AccountsFolder(folder), copies, write: false);
            var kept = write && changed > 0 ? Backup.Make(folder, Free(Path.Combine(Backup.FolderOf(folder), $"avant-historiques-{Backup.Now()}"))) : null;
            if (kept is not null) (told, _) = AccountStore.ReturnResults(Online.AccountsFolder(folder), copies, write: true);
            return (true, string.Join(Environment.NewLine, [$"{copies.Count} fichiers dans la copie.", .. told, changed == 0 ? "Rien à remettre." : kept is null ? "Rien n'est écrit : --remettre-historiques=... le fait." : $"C'est écrit. L'état d'avant est gardé dans {kept}."]));
        }
        catch (InvalidDataException error) { return (false, $"Copie refusée : {error.Message}"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return (false, $"Si le serveur tourne, arrête-le d'abord. ({error.Message})"); }
    }

    private static void Menu(string folder)
    {
        while (true)
        {
            Console.WriteLine();
            try { Console.WriteLine(State(Online.Read(folder))); } catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException) { Console.WriteLine($"Réglages illisibles : {error.Message}"); }
            Console.WriteLine("  1 : liste des comptes            5 : supprimer un compte");
            Console.WriteLine("  2 : nouveau mot de passe         6 : ouvrir ou fermer les inscriptions");
            Console.WriteLine("  3 : bannir                       7 : changer le code d'invitation");
            Console.WriteLine("  4 : débannir                     8 : sauvegarder maintenant");
            Console.WriteLine("  9 : annonce à tous les joueurs du menu");
            Console.WriteLine("  Entrée : quitter");
            switch (Ask("> "))
            {
                case "1": Say(List(folder)); break;
                case "2": Say(NewPassword(folder, Ask("Identifiant : "))); break;
                case "3": Say(Ban(folder, Ask("Identifiant : "), true)); break;
                case "4": Say(Ban(folder, Ask("Identifiant : "), false)); break;
                case "5":
                    var name = Ask("Identifiant : ");
                    if (Ask($"Supprimer {name} pour de bon ? Tape oui : ") == "oui") Say(Delete(folder, name));
                    break;
                case "6": Say(Change(folder, s => s with { SignUps = !s.SignUps })); break;
                case "7": var code = Ask("Code (vide : aucun code, tout le monde peut s'inscrire) : "); Say(Change(folder, s => s with { InvitationCode = code })); break;
                case "8": Say(Save(folder, "")); break;
                case "9": Say(Announce(folder, Ask("Texte : "))); break;
                case "": return;
            }
        }
    }

    private static string Ask(string question)
    {
        Console.Write(question);
        return Console.ReadLine()?.Trim() ?? "";
    }
}
