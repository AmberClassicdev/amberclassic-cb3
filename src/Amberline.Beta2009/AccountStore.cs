using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;

namespace Amberline.Beta2009;

/// <summary>
/// The accounts. With a folder, each account is a file with a hashed password, and only registered players come in.
/// Without one (a player alone on their own computer), any name and password is accepted and nothing is written.
/// </summary>
internal sealed class AccountStore
{
    public const int MinPassword = 10, MaxPassword = 128, MinName = 3, MaxName = 16, MinLogin = 3, MaxLogin = 24;
    private const int Iterations = 600_000, SaltSize = 16, HashSize = 32;
    private const string Prefix = "compte-", Suffix = ".json", LastIdFile = "dernier-numero.txt";

    private sealed record Record(int Id, string Name, string Salt, string Hash, int Iterations, DateTime Created, bool Banned, Dictionary<int, int>? Masteries = null, List<RunePage>? RunePages = null, string? Login = null, bool Deleted = false, Career? Career = null, Dictionary<int, int>? Runes = null)
    {
        /// <summary>The first accounts had one name for both.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public string LoginName => Login ?? Key(Name);
    }

    private static readonly byte[] NobodySalt = RandomNumberGenerator.GetBytes(SaltSize);
    private readonly string? _folder, _localMasteries, _localRunes, _localCareers, _localWon;
    private readonly ConcurrentDictionary<string, Account> _byKey = new(), _byLogin = new();
    private readonly ConcurrentDictionary<int, Account> _byId = new();
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<int, int>> _masteries = new(); // by key
    private readonly ConcurrentDictionary<string, IReadOnlyList<RunePage>> _runePages = new(); // by key
    private readonly ConcurrentDictionary<string, Career> _careers = new(); // by key
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<int, int>> _runes = new(); // by key
    private readonly SemaphoreSlim _hashing = new(Math.Max(1, Environment.ProcessorCount / 2)); // a hash is slow on purpose: leave time for the games
    private readonly Lock _writing = new();
    private int _lastId;

    /// <param name="localMasteries">Without accounts, the file that keeps the masteries by name; null to keep nothing.</param>
    /// <param name="localRunes">The same for the rune pages.</param>
    /// <param name="localCareers">The same for the last spells and the results.</param>
    /// <param name="localWon">The same for the runes that were won.</param>
    public AccountStore(string? folder, string? localMasteries = null, string? localRunes = null, string? localCareers = null, string? localWon = null)
    {
        (_folder, _localMasteries, _localRunes, _localCareers, _localWon) = (folder, localMasteries, localRunes, localCareers, localWon);
        if (folder is null)
        {
            foreach (var (key, ranks) in ReadLocal<Dictionary<int, int>>(localMasteries, Masteries.Allowed)) _masteries[key] = ranks;
            foreach (var (key, pages) in ReadLocal<List<RunePage>>(localRunes, RunePage.Sound)) _runePages[key] = RunePage.Complete(pages);
            foreach (var (key, career) in ReadLocal<Career>(localCareers, c => c.Sound)) _careers[key] = career;
            foreach (var (key, won) in ReadLocal<Dictionary<int, int>>(localWon, SoundRunes)) _runes[key] = won;
            return;
        }
        Directory.CreateDirectory(folder);
        foreach (var path in Directory.EnumerateFiles(folder, Prefix + "*" + Suffix))
        {
            if (Read(path) is not { } record) { Log.Write("accounts", $"{Path.GetFileName(path)} cannot be read: this account is closed until it is repaired"); continue; }
            _lastId = Math.Max(_lastId, record.Id);
            if (record.Deleted) { File.Delete(path); ForgetAside(record.Id); continue; }
            Know(new Account(record.Id, record.Name, record.LoginName));
            if (record.Masteries is { Count: > 0 } chosen)
            {
                if (Masteries.Allowed(chosen)) _masteries[Key(record.Name)] = chosen;
                else SetAside(path, record.Id, "maitrises", chosen, "its masteries do not follow the rules");
            }
            if (record.RunePages is { } pages)
            {
                if (RunePage.Sound(pages)) _runePages[Key(record.Name)] = RunePage.Complete(pages);
                else SetAside(path, record.Id, "pages-de-runes", pages, "its rune pages do not follow the rules");
            }
            if (record.Runes is { } runes)
            {
                if (SoundRunes(runes)) _runes[Key(record.Name)] = runes;
                else SetAside(path, record.Id, "runes-gagnees", runes, "its runes are damaged");
            }
            if (record.Career is { } career)
            {
                if (career.Sound) _careers[Key(record.Name)] = career;
                else SetAside(path, record.Id, "resultats", career, "its results are damaged");
            }
        }
        // An unreadable account keeps its number: the counter has a file of its own.
        var last = Path.Combine(folder, LastIdFile);
        if (File.Exists(last) && int.TryParse(File.ReadAllText(last), out var id)) _lastId = Math.Max(_lastId, id);
    }

    public bool IsOpen => _folder is null;
    public int Count => _byId.Count;
    public IEnumerable<Account> All => _byId.Values.OrderBy(a => a.Id);

    public Account? Find(int id) => _byId.GetValueOrDefault(id);
    public Account? Find(string? name) => name is null ? null : _byKey.GetValueOrDefault(Key(name));
    public Account? FindLogin(string? login) => login is null ? null : _byLogin.GetValueOrDefault(Key(login));

    /// <summary>The account of a summoner number, which the client uses for masteries and runes.</summary>
    public Account? FindSummoner(int number) => number > Account.FirstSummonerId ? Find(number - Account.FirstSummonerId) : null;

    /// <summary>The account of an internal name ("sum12").</summary>
    public Account? FindInternal(string? name) =>
        name is not null && name.StartsWith(Account.InternalPrefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(Account.InternalPrefix.Length), System.Globalization.NumberStyles.None, null, out var id) ? Find(id) : null;

    /// <summary>The account for this name and password, or null. It takes the same time whether the name exists or not.</summary>
    public Account? LogIn(string name, string password)
    {
        if (_folder is null)
        {
            lock (_writing)
            {
                if (Find(name) is not { } known) Know(known = new Account(++_lastId, name.Trim(), name.Trim()));
                return known;
            }
        }
        if (password.Length > MaxPassword) return null;
        var record = FindLogin(name) is not null ? Read(PathOf(Key(name))) : null;
        var hash = Hash(password, record is null ? NobodySalt : Convert.FromBase64String(record.Salt), record?.Iterations ?? Iterations);
        if (record is null || record.Banned || record.Deleted || !CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(record.Hash))) return null;
        return Find(record.Id);
    }

    /// <summary>What a new account must be told before it can exist.</summary>
    public enum Field { Login, Name, Password }

    /// <summary>Everything that is wrong with a wanted account, for the player to read. An empty name means the login.</summary>
    public List<(Field Field, string Text)> Problems(string login, string name, string password)
    {
        List<(Field, string)> problems = [];
        if (CheckLogin(login) is { } badLogin) problems.Add((Field.Login, badLogin));
        else if (Taken(FindLogin(login))) problems.Add((Field.Login, "This username is already taken."));
        if (name.Length == 0)
        {
            if (problems.Count == 0 && (login.Length > MaxName || Taken(Find(login)))) problems.Add((Field.Name, login.Length > MaxName ? $"The username is too long to be used as a summoner name ({MaxName} characters at most): choose a summoner name." : "Another player already has this name: choose a summoner name."));
        }
        else if (CheckName(name) is { } badName) problems.Add((Field.Name, badName));
        else if (Taken(Find(name))) problems.Add((Field.Name, "This summoner name is already taken."));
        if (CheckPassword(password, login) is { } badPassword) problems.Add((Field.Password, badPassword));
        return problems;
    }

    /// <summary>Creates an account. The answer is a message for the player when it is refused.</summary>
    public bool TryRegister(string login, string name, string password, [NotNullWhen(true)] out Account? account, [NotNullWhen(false)] out string? refusal)
    {
        account = null;
        refusal = _folder is null ? "This server has no accounts." : Problems(login, name, password) is [var first, ..] ? first.Text : null;
        if (refusal is not null) return false;
        if (name.Length == 0) name = login;
        var (salt, hash) = NewHash(password);
        lock (_writing)
        {
            var path = PathOf(Key(login));
            if (File.Exists(path) || Find(name) is not null) { refusal = "This name is already taken."; return false; }
            var id = _lastId + 1;
            WriteWhole(Path.Combine(_folder!, LastIdFile), System.Text.Encoding.ASCII.GetBytes(id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Write(path, new Record(id, name, salt, hash, Iterations, DateTime.UtcNow, false, Login: login));
            _lastId = id;
            Know(account = new Account(id, name, login));
        }
        return true;
    }

    /// <summary>Gives an account a new password. False when there is no such account, or when accounts have no password here.</summary>
    public bool SetPassword(Account account, string password)
    {
        if (_folder is null) return false;
        var (salt, hash) = NewHash(password);
        return Change(account, record => record with { Salt = salt, Hash = hash, Iterations = Iterations });
    }

    public bool SetBanned(Account account, bool banned) => _folder is not null && Change(account, record => record with { Banned = banned });
    public bool IsBanned(Account account) => _folder is not null && Read(PathOf(account.Login)) is { Banned: true };

    /// <summary>
    /// Deletes an account. It is only marked: the server may be running beside the program that does it. A server forgets a marked account
    /// when it starts, or when somebody wants its name.
    /// </summary>
    public bool Delete(Account account) => _folder is not null && Change(account, record => record with { Deleted = true, Masteries = null, RunePages = null, Career = null, Runes = null });
    /// <summary>The same from the running server, which can forget the account at once.</summary>
    public bool Erase(Account account) => Delete(account) && !Taken(account);
    private bool IsDeleted(Account account) => _folder is not null && Read(PathOf(account.Login)) is { Deleted: true };
    /// <summary>False once the account is banned or deleted. A file that cannot be read right now says nothing.</summary>
    public bool MayStay(Account account) => _folder is null || Read(PathOf(account.Login)) is not ({ Banned: true } or { Deleted: true });

    /// <summary>Another text after each change of the password: a login from before the change must not go on.</summary>
    public string PasswordMark(Account account) => _folder is null ? "" : Read(PathOf(account.Login))?.Salt ?? "?";

    /// <summary>Whether this account still holds its names; a deleted one is forgotten here.</summary>
    private bool Taken(Account? account)
    {
        if (account is null) return false;
        if (!IsDeleted(account)) return true;
        lock (_writing)
        {
            File.Delete(PathOf(account.Login));
            ForgetAside(account.Id);
            _byKey.TryRemove(Key(account.Name), out _); _byLogin.TryRemove(account.Login, out _); _byId.TryRemove(account.Id, out _);
            _masteries.TryRemove(Key(account.Name), out _); _runePages.TryRemove(Key(account.Name), out _); _careers.TryRemove(Key(account.Name), out _); _runes.TryRemove(Key(account.Name), out _);
        }
        return false;
    }

    /// <summary>The masteries of a player: number to rank.</summary>
    public IReadOnlyDictionary<int, int> MasteriesOf(Account account) => _masteries.GetValueOrDefault(Key(account.Name)) ?? Masteries.None;

    /// <summary>Keeps the masteries of a player. False when they do not follow the rules or cannot be kept.</summary>
    public bool SetMasteries(Account account, IReadOnlyDictionary<int, int> ranks)
    {
        if (!Masteries.Allowed(ranks)) return false;
        var copy = new Dictionary<int, int>(ranks);
        if (_folder is not null && !Change(account, record => record with { Masteries = copy })) return false;
        _masteries[Key(account.Name)] = copy;
        if (_folder is null) WriteLocal(_localMasteries, _masteries);
        return true;
    }

    /// <summary>The rune pages of a player.</summary>
    public IReadOnlyList<RunePage> RunePagesOf(Account account) => _runePages.GetValueOrDefault(Key(account.Name)) ?? RunePage.NewBook;

    /// <summary>Keeps the rune pages of a player. False when they do not follow the rules or cannot be kept.</summary>
    public bool SetRunePages(Account account, IReadOnlyList<RunePage> book)
    {
        if (!RunePage.Sound(book)) return false;
        if (_folder is not null && !Change(account, record => record with { RunePages = [.. book] })) return false;
        _runePages[Key(account.Name)] = book;
        if (_folder is null) WriteLocal(_localRunes, _runePages);
        return true;
    }

    /// <summary>The runes that a player won: number of copies by rune. They only count on a server where runes are won.</summary>
    public IReadOnlyDictionary<int, int> RunesOf(Account account) => _runes.GetValueOrDefault(Key(account.Name)) ?? Masteries.None;

    private static bool SoundRunes(Dictionary<int, int> runes) => runes.All(r => r is { Key: > 0, Value: > 0 and < 1000 });

    public bool SetRunes(Account account, IReadOnlyDictionary<int, int> runes)
    {
        var copy = new Dictionary<int, int>(runes);
        if (_folder is not null && !Change(account, record => record with { Runes = copy })) return false;
        _runes[Key(account.Name)] = copy;
        if (_folder is null) WriteLocal(_localWon, _runes);
        return true;
    }

    /// <summary>The last spells and the results of a player.</summary>
    public Career CareerOf(Account account) => _careers.GetValueOrDefault(Key(account.Name)) ?? Career.New;

    public bool SetSpells(Account account, int first, int second) =>
        CareerOf(account) is var career && ((career.Spell1, career.Spell2) == (first, second) || SetCareer(account, career with { Spell1 = first, Spell2 = second }));

    /// <summary>Keeps the results of a player. False when they cannot be kept.</summary>
    public bool SetCareer(Account account, Career career)
    {
        if (!career.Sound) return false;
        if (_folder is not null && !Change(account, record => record with { Career = career })) return false;
        _careers[Key(account.Name)] = career;
        if (_folder is null) WriteLocal(_localCareers, _careers);
        return true;
    }

    // Without accounts, a file for everybody: what each name chose.
    private static Dictionary<string, T> ReadLocal<T>(string? path, Func<T, bool> isSound) where T : class
    {
        if (!File.Exists(path)) return [];
        byte[] content = [];
        try
        {
            content = File.ReadAllBytes(path);
            var read = JsonSerializer.Deserialize<Dictionary<string, T?>>(content) ?? [];
            var sound = read.Where(r => r.Value is not null && isSound(r.Value)).ToDictionary(r => r.Key, r => r.Value!);
            // The next choice writes the file again without the others.
            if (sound.Count < read.Count) Keep(path + $".illisible-{Sum(content)}", content, $"{Path.GetFileName(path)}: some of it does not follow the rules");
            return sound;
        }
        catch (JsonException error) { Keep(path + $".illisible-{Sum(content)}", content, $"{Path.GetFileName(path)} not read: {error.Message}"); return []; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("accounts", $"{Path.GetFileName(path)} not read: {error.Message}"); return []; }
    }

    private const string AsidePrefix = "illisible-";

    /// <summary>
    /// Keeps a part of an account that cannot be used: the next change of the account writes over it. The name does not start like that of an account,
    /// so nobody reads it as one, and the backups take it.
    /// </summary>
    private void SetAside<T>(string path, int id, string what, T part, string why)
    {
        var content = JsonSerializer.SerializeToUtf8Bytes(part, Readable);
        Keep(Path.Combine(_folder!, $"{AsidePrefix}{id}-{what}-{Sum(content)}{Suffix}"), content, $"{Path.GetFileName(path)}: {why}");
    }

    private static string Sum(byte[] content) => Convert.ToHexString(SHA256.HashData(content))[..8].ToLowerInvariant();

    // The same content has the same name: starting again makes no other copy.
    private static void Keep(string to, byte[] content, string why)
    {
        try
        {
            if (!File.Exists(to)) WriteWhole(to, content);
            Log.Write("accounts", $"{why}, not used. Kept in {Path.GetFileName(to)}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("accounts", $"{why}, not used, and NOT KEPT: {error.Message}"); }
    }

    private void ForgetAside(int id) { foreach (var path in Directory.GetFiles(_folder!, $"{AsidePrefix}{id}-*{Suffix}")) File.Delete(path); }

    /// <summary>
    /// Puts back the results of the accounts out of older copies of their files, with the games played since. Nothing else of an account changes. The
    /// server must be stopped: it would write its own over them. Gives one line for each account that changes, or that is refused, and how many change.
    /// </summary>
    public static (List<string> Told, int Changed) ReturnResults(string folder, IEnumerable<(string Name, byte[] Content)> copies, bool write)
    {
        List<string> told = [];
        var changed = 0;
        foreach (var (name, content) in copies.Where(c => c.Name.StartsWith(Prefix, StringComparison.Ordinal) && c.Name.EndsWith(Suffix, StringComparison.Ordinal) && c.Name == Path.GetFileName(c.Name)).OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            if (Parse(content) is not { } copy) { told.Add($"{name} : la copie est illisible, compte laissé tel quel."); continue; }
            if (copy.Career is not { } before) continue;
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) { told.Add($"{name} : ce compte n'existe plus, rien n'est remis."); continue; }
            if (Read(path) is not { Deleted: false } now) { told.Add($"{name} : le compte est illisible ou supprimé, laissé tel quel."); continue; }
            // Somebody else can have taken the name of a deleted account.
            if (now.Id != copy.Id || now.Created != copy.Created) { told.Add($"{name} : ce n'est plus le même compte, laissé tel quel."); continue; }
            if (!before.Sound || now.Career is { Sound: false }) { told.Add($"{name} : résultats abîmés {(before.Sound ? "dans le compte" : "dans la copie")}, laissé tel quel."); continue; }
            var joined = (now.Career ?? before).Rejoin(before);
            var (had, has) = (now.Career?.Recent?.Count ?? 0, joined.Recent!.Count);
            if (now.Career is { } same && (same.Wins, same.Losses, same.Leaves) == (joined.Wins, joined.Losses, joined.Leaves) && (same.Recent ?? []).SequenceEqual(joined.Recent)) continue;
            changed++;
            if (write) Write(path, now with { Career = joined });
            told.Add($"{name} : {had} parties, {has} avec la copie ; victoires {now.Career?.Wins ?? 0} -> {joined.Wins}, défaites {now.Career?.Losses ?? 0} -> {joined.Losses}, abandons {now.Career?.Leaves ?? 0} -> {joined.Leaves}.");
        }
        return (told, changed);
    }

    private void WriteLocal<T>(string? path, ConcurrentDictionary<string, T> choices)
    {
        if (path is null) return;
        try { lock (_writing) WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(choices, Readable)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Log.Write("accounts", $"{Path.GetFileName(path)} not kept: {error.Message}"); }
    }

    /// <summary>Why a login is refused, or null.</summary>
    public static string? CheckLogin(string login) =>
        login.Length is < MinLogin or > MaxLogin || login.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '_')) ? $"The username must have {MinLogin} to {MaxLogin} characters: letters without accents, digits or _, no spaces." : null;

    /// <summary>Why a summoner name is refused, or null. Letters are limited to plain ones so that two names cannot look the same.</summary>
    public static string? CheckName(string name) =>
        name.Length is < MinName or > MaxName ? $"The summoner name must have {MinName} to {MaxName} characters."
        : name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not (' ' or '_')) ? "The summoner name can only have letters without accents, digits, spaces and _."
        : name != name.Trim() || name.Contains("  ", StringComparison.Ordinal) ? "The summoner name cannot start or end with a space, or have two in a row."
        : Key(name).Length < MinName ? $"The summoner name must have at least {MinName} letters or digits."
        : null;

    public static string? CheckPassword(string password, string name) =>
        password.Length is < MinPassword or > MaxPassword ? $"The password must have {MinPassword} to {MaxPassword} characters."
        : string.Equals(Key(password), Key(name), StringComparison.Ordinal) ? "The password must be different from the username."
        : password.Distinct().Count() < 4 ? "This password is too simple."
        : null;

    /// <summary>Two names with the same key are the same name.</summary>
    public static string Key(string name) => name.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();

    private void Know(Account account) => (_byKey[Key(account.Name)], _byLogin[Key(account.Login)], _byId[account.Id]) = (account, account, account);

    private string PathOf(string key) => Path.Combine(_folder!, Prefix + key + Suffix);

    private bool Change(Account account, Func<Record, Record> change)
    {
        lock (_writing)
        {
            var path = PathOf(account.Login); // a known login is safe in a path
            if (Read(path) is not { Deleted: false } record) return false;
            Write(path, change(record));
            return true;
        }
    }

    private (string Salt, string Hash) NewHash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(Hash(password, salt, Iterations)));
    }

    private byte[] Hash(string password, byte[] salt, int iterations)
    {
        _hashing.Wait();
        try { return Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashSize); }
        finally { _hashing.Release(); }
    }

    private static Record? Read(string path)
    {
        try { return Parse(File.ReadAllBytes(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private static Record? Parse(byte[] content)
    {
        try
        {
            var record = JsonSerializer.Deserialize<Record>(content);
            if (record is not { Id: > 0, Iterations: > 0, Name: not null, Salt: not null, Hash: not null }) return null;
            return Convert.FromBase64String(record.Hash).Length == HashSize && Convert.FromBase64String(record.Salt).Length > 0 ? record : null;
        }
        catch (Exception error) when (error is JsonException or FormatException) { return null; }
    }

    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true };
    private static void Write(string path, Record record) => WriteWhole(path, JsonSerializer.SerializeToUtf8Bytes(record, Readable));

    /// <summary>Writes a file so that a power cut leaves the old content or the new one, never a half.</summary>
    public static void WriteWhole(string path, byte[] content)
    {
        var part = path + ".part";
        using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(content);
            file.Flush(flushToDisk: true);
        }
        // On Windows, whoever reads the old file at this moment (a backup, an antivirus) blocks it for an instant.
        for (var left = 20; ; left--)
        {
            try { File.Move(part, path, overwrite: true); return; }
            catch (Exception error) when (left > 0 && OperatingSystem.IsWindows() && error is (IOException or UnauthorizedAccessException)) { Thread.Sleep(50); }
        }
    }
}

/// <summary>Counts events per key (an address, a name) and says when there were too many lately.</summary>
internal sealed class Throttle(int limit, TimeSpan window)
{
    private const int MaxKeys = 20_000;
    private readonly Dictionary<string, Queue<long>> _events = [];
    private readonly Lock _gate = new();

    public bool IsOver(string key)
    {
        lock (_gate) return Recent(key) is { } events && events.Count >= limit;
    }

    public void Add(string key)
    {
        lock (_gate)
        {
            if (_events.Count >= MaxKeys) foreach (var old in _events.Keys.ToArray()) Recent(old);
            if (Recent(key) is not { } events) _events[key] = events = new();
            events.Enqueue(Environment.TickCount64);
            if (events.Count > limit) events.Dequeue();
        }
    }

    /// <summary>Counts one event unless there were too many already.</summary>
    public bool TryAdd(string key)
    {
        lock (_gate)
        {
            if (IsOver(key)) return false;
            Add(key);
            return true;
        }
    }

    private Queue<long>? Recent(string key)
    {
        if (!_events.TryGetValue(key, out var events)) return null;
        var start = Environment.TickCount64 - (long)window.TotalMilliseconds;
        while (events.TryPeek(out var at) && at < start) events.Dequeue();
        if (events.Count > 0) return events;
        _events.Remove(key);
        return null;
    }
}
