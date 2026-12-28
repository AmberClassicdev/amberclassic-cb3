namespace Amberline.Beta2009;

/// <summary>
/// Who gets a champion kill, who assisted, and the gold for it. Sources, all of the beta itself:
/// DATA/Globals/bounty.inibin for the numbers, HeroBounty::GetBounty of the client for the formula,
/// HeroEventManager (OnDamageTaken, OnDie, OnChampionKill) for the records and the streaks, and events_TimerForAssist and events_TimeForMultiKill of Constants.var for the times.
/// </summary>
internal sealed partial class Spells
{
    private const float AssistTime = 10; // events_TimerForAssist
    private const float MultiKillTime = 8; // events_TimeForMultiKill; that it runs from the previous kill is a guess
    private const int MostHurts = 50; // HeroEventManager::OnDamageTaken keeps no more

    private readonly record struct Hurt(Unit Champion, float Time, float Physical, float Magical);

    private sealed class KillRecord
    {
        public int KillStreak { get; set; }
        public int DeathStreak { get; set; }
        public int KillsInARow { get; set; }
        public float LastKill { get; set; } = float.NegativeInfinity;
        public List<Hurt> Hurts { get; } = [];
        public IReadOnlyList<(Unit Champion, float Physical, float Magical)> Assists { get; set; } = [];
        public float Gold { get; set; }
    }

    private readonly Dictionary<Unit, KillRecord> _records = [];
    private Bounty? _bounty;
    private bool _firstBlood;

    /// <summary>What a champion is worth: bounty.inibin, read as HeroBounty::Load does.</summary>
    internal sealed class Bounty(CharacterData data)
    {
        private readonly float _base = data.Number("Global*BaseGold", 100), _firstBlood = data.Number("Global*FirstBloodBonus", 100),
            _killBonus = data.Number("KillStreak*KillStreakBonus", .3f), _mostBonus = data.Number("KillStreak*MaxKillStreakBonus", 10),
            _deathPenalty = data.Number("DeathStreak*DeathStreakPenalty", .3f), _leastPenalty = data.Number("DeathStreak*MinDeathStreakPenalty", .3f);
        private readonly int _killsForStreak = (int)data.Number("KillStreak*MinKillsForStreak", 2), _deathsForStreak = (int)data.Number("DeathStreak*MinDeathsForStreak", 2);

        /// <summary>
        /// The part that those who assisted share: 0.75, "reduced to 70% from 75%" by the patch of 2 September 2009. The client never reads this value,
        /// so its symbols do not name it: the name was found by trying words against the hash of the file.
        /// </summary>
        public float AssistPool { get; } = data.Number("Assist*GoldPoolForAssist");

        /// <summary>HeroBounty::GetBounty. The streaks are those before this death.</summary>
        public float Of(int killStreak, int deathStreak, bool isFirstBlood)
        {
            var deaths = deathStreak + 1;
            var factor = killStreak >= _killsForStreak ? Math.Min(_mostBonus, MathF.Pow(1 + _killBonus, killStreak - _killsForStreak + 1))
                : deaths >= _deathsForStreak ? Math.Max(_leastPenalty, MathF.Pow(1 - _deathPenalty, deaths - _deathsForStreak + 1))
                : 1;
            return _base * factor + (isFirstBlood ? _firstBlood : 0);
        }
    }

    private KillRecord RecordOf(Unit champion)
    {
        if (!_records.TryGetValue(champion, out var record)) _records[champion] = record = new();
        return record;
    }

    /// <summary>A champion is about to lose this much health.</summary>
    private void RememberHurt(Unit source, Unit target, float amount, string type)
    {
        if (target.Kind != UnitKind.Hero) return;
        var champion = Known(source)?.Master ?? source;
        if (champion.Kind != UnitKind.Hero || champion.Team == target.Team) return;
        var hurts = RecordOf(target).Hurts;
        if (hurts.Count == MostHurts) hurts.RemoveAt(0);
        var isMagic = type == "MAGIC_DAMAGE";
        hurts.Add(new(champion, _host.Time, isMagic ? 0 : amount, isMagic ? amount : 0));
    }

    /// <summary>When something else than a champion strikes the last blow, the last champion who hurt the victim gets the kill.</summary>
    private Unit KillerOf(Unit victim, Unit killer)
    {
        if (victim.Kind != UnitKind.Hero || killer.Kind == UnitKind.Hero && killer.Team != victim.Team) return killer;
        return RecordOf(victim).Hurts is [.., var last] && last.Time >= _host.Time - AssistTime ? last.Champion : killer;
    }

    /// <summary>Gold for the kill and the assists, then the streaks. To call once for each death of a champion, with the killer of <see cref="KillerOf"/>.</summary>
    private void SettleKill(Unit victim, Unit killer, Unit? goldGoesTo)
    {
        var record = RecordOf(victim);
        var assists = record.Hurts.Where(h => h.Champion != killer && h.Time >= _host.Time - AssistTime).GroupBy(h => h.Champion)
            .Select(g => (g.Key, g.Sum(h => h.Physical), g.Sum(h => h.Magical))).ToArray();
        record.Hurts.Clear();
        record.Assists = assists;
        if (killer.Kind == UnitKind.Hero && killer.Team != victim.Team)
        {
            _bounty ??= new(_data.Table("HeroPak_client.zip", "DATA/Globals/bounty.inibin"));
            var gold = _bounty.Of(record.KillStreak, record.DeathStreak, !_firstBlood);
            _firstBlood = true;
            record.Gold = gold;
            GiveGold(goldGoesTo ?? killer, victim, gold);
            foreach (var (champion, _, _) in assists)
            {
                GiveGold(champion, victim, gold * _bounty.AssistPool * AssistShare(victim, champion));
                ForBuffs(champion, "BuffOnAssist", c => c.Set("Target", victim));
            }
            var winner = RecordOf(killer);
            winner.KillStreak++;
            winner.KillsInARow = _host.Time - winner.LastKill <= MultiKillTime ? winner.KillsInARow + 1 : 1;
            winner.LastKill = _host.Time;
            winner.DeathStreak = 0;
            record.DeathStreak++;
        }
        record.KillStreak = 0;
    }

    /// <summary>Those who hurt this champion in the ten seconds before its last death, without the one who got the kill, and how much.</summary>
    public IReadOnlyList<(Unit Champion, float Physical, float Magical)> AssistsOn(Unit victim) => _records.GetValueOrDefault(victim)?.Assists ?? [];

    /// <summary>
    /// The part of the assists on the last death of this champion that goes to one of them. "[text not copied]" came with the patch
    /// of 2 September 2009, so the beta did not; ParamsAssist of its client has the damage and a percentage. That one follows from the other is a guess.
    /// </summary>
    public float AssistShare(Unit victim, Unit champion)
    {
        var assists = AssistsOn(victim);
        var total = assists.Sum(a => a.Physical + a.Magical);
        return total > 0 ? assists.Where(a => a.Champion == champion).Sum(a => a.Physical + a.Magical) / total : 0;
    }

    /// <summary>What the last death of this champion was worth to its killer.</summary>
    public float GoldFor(Unit victim) => _records.GetValueOrDefault(victim)?.Gold ?? 0;

    /// <summary>How many champions this one killed with little time between them, the last one included.</summary>
    public int KillsInARow(Unit champion) => _records.GetValueOrDefault(champion)?.KillsInARow ?? 0;
}
