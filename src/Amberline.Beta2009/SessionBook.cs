using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// The logins that can go on after a lost connection or a restart of the server. The lobby client of 2009 connects again by itself and shows
/// the token of its login; without this the menu stays open but nothing in it works any more. The file only holds the fingerprints of the tokens.
/// </summary>
internal sealed class SessionBook
{
    private static readonly TimeSpan Longest = TimeSpan.FromHours(12), Away = TimeSpan.FromHours(1);

    private sealed record Entry(int AccountId, DateTime Until, string PasswordMark);

    private readonly string? _path;
    private readonly Dictionary<string, Entry> _entries = [];
    private readonly Lock _gate = new();

    /// <param name="path">Null to remember nothing once the program is closed.</param>
    public SessionBook(string? path)
    {
        _path = path;
        try { if (path is not null && File.Exists(path)) _entries = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllBytes(path)) ?? []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { Log.Write("lobby", $"the open logins could not be read, everybody logs in again: {error.Message}"); }
    }

    public void Open(Session session, string passwordMark) => Set(session.Token, new(session.Account.Id, DateTime.UtcNow + Longest, passwordMark));

    /// <summary>The connection is lost: the player has an hour to come back.</summary>
    public void Lost(Session session)
    {
        lock (_gate) if (_entries.TryGetValue(Key(session.Token), out var entry)) Set(session.Token, entry with { Until = DateTime.UtcNow + Away });
    }

    /// <summary>The login is over: logged out, sent away, or replaced by another one.</summary>
    public void Close(Session session) => Set(session.Token, null);

    /// <summary>Ends every login of an account.</summary>
    public void CloseAll(int accountId)
    {
        lock (_gate)
        {
            foreach (var key in _entries.Where(e => e.Value.AccountId == accountId).Select(e => e.Key).ToArray()) _entries.Remove(key);
            Save();
        }
    }

    /// <summary>The account a token belongs to, and the mark its password had then; or null.</summary>
    public (int AccountId, string PasswordMark)? Find(string token)
    {
        lock (_gate) return _entries.TryGetValue(Key(token), out var entry) && entry.Until > DateTime.UtcNow ? (entry.AccountId, entry.PasswordMark) : null;
    }

    private void Set(string token, Entry? entry)
    {
        lock (_gate)
        {
            if (entry is null) { if (!_entries.Remove(Key(token))) return; }
            else _entries[Key(token)] = entry;
            foreach (var old in _entries.Where(e => e.Value.Until <= DateTime.UtcNow).Select(e => e.Key).ToArray()) _entries.Remove(old);
            Save();
        }
    }

    private void Save()
    {
        if (_path is null) return;
        try { AccountStore.WriteWhole(_path, JsonSerializer.SerializeToUtf8Bytes(_entries)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("lobby", $"the open logins could not be saved: {error.Message}"); }
    }

    private static string Key(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
