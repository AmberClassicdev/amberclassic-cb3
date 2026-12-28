using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>Who is a friend of whom, and who asked. One file per account, or nothing written when there is no folder.</summary>
internal sealed class FriendStore
{
    public const int MaxFriends = 200, MaxRequests = 50, MaxGroup = 40;

    internal sealed class Entry
    {
        /// <summary>Friends by account number, with the group they are shown in.</summary>
        public Dictionary<int, string> Friends { get; init; } = [];
        /// <summary>Those this player asked, who did not answer yet, with their group.</summary>
        public Dictionary<int, string> Asked { get; init; } = [];
        /// <summary>Those who asked this player.</summary>
        public HashSet<int> Requests { get; init; } = [];
        /// <summary>Where everybody is a friend of everybody: the groups this player put others in.</summary>
        public Dictionary<int, string> Groups { get; init; } = [];
    }

    private readonly string? _folder;
    private readonly Dictionary<int, Entry> _entries = [];

    public FriendStore(string? folder)
    {
        _folder = folder;
        if (folder is not null) Directory.CreateDirectory(folder);
    }

    /// <summary>The caller holds the chat's lock.</summary>
    public Entry Of(int account)
    {
        if (_entries.TryGetValue(account, out var entry)) return entry;
        if (_folder is not null && File.Exists(PathOf(account)))
        {
            try { entry = JsonSerializer.Deserialize<Entry>(File.ReadAllBytes(PathOf(account))); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                Log.Write("chat", $"{Path.GetFileName(PathOf(account))} cannot be read, it is set aside: {error.Message}");
                try { File.Move(PathOf(account), PathOf(account) + ".illisible", overwrite: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        return _entries[account] = entry ?? new();
    }

    public void Save(params ReadOnlySpan<int> accounts)
    {
        if (_folder is null) return;
        foreach (var account in accounts)
        {
            try { AccountStore.WriteWhole(PathOf(account), JsonSerializer.SerializeToUtf8Bytes(Of(account))); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("chat", $"friends of account {account} not saved: {error.Message}"); }
        }
    }

    /// <summary>The caller holds the chat's lock.</summary>
    public void Forget(int account)
    {
        var mine = Of(account);
        foreach (var other in mine.Friends.Keys.Concat(mine.Asked.Keys).Concat(mine.Requests).Distinct().ToArray())
        {
            var entry = Of(other);
            entry.Friends.Remove(account);
            entry.Asked.Remove(account);
            entry.Requests.Remove(account);
            Save(other);
        }
        _entries.Remove(account);
        if (_folder is null) return;
        try { File.Delete(PathOf(account)); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("chat", $"{Path.GetFileName(PathOf(account))} not removed: {error.Message}"); }
    }

    private string PathOf(int account) => Path.Combine(_folder!, $"amis-{account}.json");
}
