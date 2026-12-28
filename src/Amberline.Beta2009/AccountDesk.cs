using System.Security.Cryptography;
using System.Text;

namespace Amberline.Beta2009;

/// <summary>What the owner can change while the server runs: who may make an account.</summary>
internal sealed record Door(bool SignUps, string InvitationCode);

/// <summary>
/// Creates and changes accounts for people outside of the game, from the web page or the launcher, under the limits of another Amberline server's
/// sign-up page: twelve tries an hour from one address and thirty new accounts an hour in all, ten changes an hour from one address and sixty in all.
/// </summary>
internal sealed class AccountDesk(AccountStore accounts, Func<Door> door)
{
    public const string TooMany = "Too many attempts. Try again in an hour.";
    private const string All = "all";
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private readonly Throttle _tries = new(12, Hour), _created = new(30, Hour), _changes = new(10, Hour), _allChanges = new(60, Hour);

    /// <summary>Name, present password, new password and address: why it is refused, or null.</summary>
    public required Func<string, string, string, string, string?> ChangePassword { get; init; }
    /// <summary>Name, password and address: why it is refused, or null.</summary>
    public required Func<string, string, string, string?> Delete { get; init; }

    /// <summary>Told about each new account.</summary>
    public Action<Account> Created { get; init; } = _ => { };

    public Door Door => door();

    /// <summary>What is wrong with a wanted account, by the name of the field of the form; nothing when the account was made.</summary>
    public List<(string? Field, string Text)> Register(string login, string name, string password, string code, string from)
    {
        var now = door();
        if (!now.SignUps) return [(null, "Sign-ups are closed.")];
        if (!_tries.TryAdd(from) || _created.IsOver(All)) return [(null, TooMany)];
        var problems = accounts.Problems(login, name, password)
            .Select(p => ((string?)(p.Field switch { AccountStore.Field.Login => "username", AccountStore.Field.Name => "summoner", _ => "password" }), p.Text)).ToList();
        if (now.InvitationCode.Length > 0 && !Same(now.InvitationCode, code.Trim())) problems.Add(("code", "This server's invitation code is needed."));
        if (problems.Count > 0) return problems;
        if (!accounts.TryRegister(login, name, password, out var account, out var refusal)) return [(null, refusal)];
        _created.Add(All);
        Log.Write("accounts", $"{account.Name} registered as number {account.Id}, from {from}");
        Created(account);
        return [];
    }

    /// <summary>Counts a try to change or delete an account from outside of the game.</summary>
    public bool MayChange(string from) => _changes.TryAdd(from) && _allChanges.TryAdd(All);

    private static bool Same(string one, string other) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(one)), SHA256.HashData(Encoding.UTF8.GetBytes(other)));
}
