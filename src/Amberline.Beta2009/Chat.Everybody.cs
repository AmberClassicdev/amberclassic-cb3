namespace Amberline.Beta2009;

/// <summary>
/// A server where everybody is a friend of everybody, new players included, with nothing to ask or accept. The client of 2009 takes a new name
/// into its open list when the server sends one, so nobody has to log in again.
/// </summary>
internal sealed partial class Chat
{
    /// <summary>How long the list of all players is used before the bans are looked at again: they are in the files of the accounts.</summary>
    private static readonly TimeSpan ListKept = TimeSpan.FromSeconds(10);
    private int[] _everyone = [];
    private long _everyoneUntil = long.MinValue;

    public bool EverybodyIsFriends { get; init; }

    /// <summary>All players but this one, without those who are banned.</summary>
    private IEnumerable<int> EverybodyBut(int account)
    {
        if (Environment.TickCount64 >= _everyoneUntil)
        {
            _everyone = [.. accounts.All.Where(accounts.MayStay).Select(a => a.Id)];
            _everyoneUntil = Environment.TickCount64 + (long)ListKept.TotalMilliseconds;
        }
        return _everyone.Where(id => id != account);
    }

    /// <summary>A new account: whoever is in the menu sees the name appear.</summary>
    public void Welcome(Account account)
    {
        if (!EverybodyIsFriends) return;
        lock (_gate)
        {
            _everyoneUntil = long.MinValue;
            foreach (var user in _users.Values.Where(u => u.HasList && u.Account != account)) Push(user.Account.Id, Item(user.Account.Id, account.Id));
        }
    }
}
