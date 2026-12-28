using System.Numerics;
using Amberline.Beta2009;

/// <summary>Every spell cut off on its way: the one who casts it or the one it is for dies, is stunned, silenced or cleansed while it lasts.</summary>
internal sealed partial class BetaChecks
{
    public void Interruptions(string[] only) => CutOff(only, null,
        [
            ("the caster dies", () => Kill(_enemy, _hero)),
            ("the target dies", () => Kill(_hero, _enemy)),
            ("the friend dies", () => Kill(_enemy, _friend)),
            ("the caster is stunned", () => _world.Spells.GiveBuff(_hero, _enemy, "Stun", 1)),
            ("the caster is silenced", () => _world.Spells.GiveBuff(_hero, _enemy, "Silence", 1)),
            ("all are cleansed", () => { foreach (var u in new[] { _hero, _enemy, _friend }) { _world.Spells.SetSummonerSpells(u, "SummonerBoost", null); _world.Spells.Request(u, Fighter.SummonerSlots, u.Position, u.Position, u.Id); } }),
            ("the target jumps away", () => _world.Spells.Request(_enemy, Fighter.SummonerSlots + 1, _enemy.Position + new Vector2(400, 0), _enemy.Position + new Vector2(400, 0), 0)),
            ("the caster jumps away", () => _world.Spells.Request(_hero, Fighter.SummonerSlots + 1, _hero.Position - new Vector2(400, 0), _hero.Position - new Vector2(400, 0), 0)),
        ]);

    /// <summary>The same while a spell of somebody else throws, leads, shields or hides one of the two.</summary>
    public void Clashes(string[] only)
    {
        void Theirs(int slot, Unit on) => _world.Spells.Request(_enemy, slot, on.Position, on.Position + new Vector2(1, 0), on.Id);
        foreach (var (rival, slot, self, what) in new[]
        {
            ("ChemicalMan", 2, false, "Fling throws the caster"), ("Minotaur", 1, false, "Headbutt pushes the caster"), ("Minotaur", 0, true, "Pulverize throws the caster up"),
            ("FiddleSticks", 0, false, "Terrify leads the caster"), ("Armordillo", 2, false, "Puncturing Taunt leads the caster"), ("Judicator", 1, true, "Intervention keeps the target"),
            ("FallenAngel", 2, true, "Black Shield keeps the target"), ("MasterYi", 0, false, "Alpha Strike hides the target"), ("DarkChampion", 3, true, "Undying Rage keeps the target"),
            ("DarkChampion", 2, false, "the target spins through the caster"), ("Armsmaster", 1, false, "the target leaps on the caster"), ("Voidwalker", 3, false, "Riftwalk moves the target"),
            ("Tristana", 3, false, "Buster Shot pushes the caster"), ("Wolfman", 3, false, "Infinite Duress holds the caster"), ("SadMummy", 0, false, "Bandage Toss reaches the caster"),
        })
            CutOff(only, rival, [($"{rival}: {what}", () => Theirs(slot, self ? _enemy : _hero))]);
    }

    /// <summary>The same when one of the two goes where a spell cannot follow: hidden, an egg, a spirit that burns on, or dead and brought back.</summary>
    public void Vanishings(string[] only)
    {
        void Hide(int slot) => _world.Spells.Request(_enemy, slot, _enemy.Position, _enemy.Position, _enemy.Id);
        foreach (var (rival, what, act) in new (string, string, Action)[]
        {
            ("Twitch", "the target hides", () => Hide(0)), ("Evelynn", "the target fades away", () => Hide(1)),
            ("Cryophoenix", "the target becomes an egg", () => Kill(_hero, _enemy)), ("Lich", "the target dies and fights on", () => Kill(_hero, _enemy)),
            ("Chronokeeper", "the target dies and comes back", () => { Hide(3); Wait(.6f); Kill(_hero, _enemy); }),
            ("+Chronokeeper", "the caster dies and comes back", () => { _world.Spells.Request(_friend, 3, _hero.Position, _hero.Position, _hero.Id); Wait(.6f); Kill(_enemy, _hero); }),
        })
            // Each moment in a game of its own: Anivia becomes an egg only once in four minutes.
            foreach (var moment in new[] { .1f, .35f, .8f, 1.6f, 3.2f }) CutOff(only, rival, [($"{rival}: {what}", act)], moment);
    }

    private void CutOff(string[] only, string? rival, (string Name, Action Do)[] events, params float[] moments)
    {
        if (moments.Length == 0) moments = [.1f, .35f, .8f, 1.6f, 3.2f];
        // Focus of Ashe grows as long as she does not attack.
        static string NoLuck(string state) => System.Text.RegularExpressions.Regex.Replace(state, "crit \\S+| attack 41| attack (?= sealed)", "");
        List<Unit> Helpers() => [.. _world.Units.Where(u => u.Kind != UnitKind.Monster && !u.IsDead)];
        foreach (var champion in Catalog.Champions.Select(c => c.Skin).Where(c => only.Length == 0 || only.Contains(c)))
            for (var slot = 0; slot < 4; slot++)
            {
                var wrong = new List<string>();
                if (rival?.TrimStart('+') == champion) break;
                // A name with a + is that of the friend.
                Scene(champion, friend: rival?[0] == '+' ? rival[1..] : "Sion", enemy: rival is null || rival[0] == '+' ? champion == "Annie" ? "Ryze" : "Annie" : rival);
                foreach (var s in new[] { 0, 1, 2, 3 }) Learn(s);
                foreach (var u in new[] { _friend, _enemy }) _world.Spells.RaiseTo(u, 18);
                if (rival is not null) for (var i = 0; i < 18; i++) _world.Spells.Upgrade(rival[0] == '+' ? _friend : _enemy, i % 4);
                // Those two burn until the key is pressed again.
                if (_fighter.Slots[slot].Spell is not { Name: not ("GlacialStorm" or "Radiance") } spell) continue;
                // And these are on after an odd number of casts.
                if (moments.Length == 1 && spell.Name is ("FrostShot" or "PoisonTrail")) continue;
                _world.Spells.ConditionsMet = true; _world.HeroesActAlone = false;
                foreach (var u in new[] { _hero, _enemy }) _world.Spells.SetSummonerSpells(u, null, "SummonerFlash");
                Wait(20);
                var (at, there, with) = (_hero.Position, _enemy.Position, _friend.Position);
                foreach (var (name, act) in events)
                    foreach (var moment in moments)
                    {
                        void Settle()
                        {
                            foreach (var u in new[] { _hero, _enemy, _friend }) { if (u.IsDead) _world.Raise(u); _world.StopHero(u); }
                            (_hero.Position, _enemy.Position, _friend.Position) = (at, there, with);
                            Refresh(); foreach (var u in new[] { _hero, _enemy, _friend }) _world.Spells.SetNoCooldowns(u, true);
                        }
                        Settle(); Wait(1);
                        var (hero, enemy, friend, buffs, enemyBuffs, others) = (State(_hero), State(_enemy), State(_friend), Lasting(_hero), Lasting(_enemy), Helpers().Count);
                        if (SomeoneFor(spell) is not { } on) continue;
                        var ended = new Dictionary<Unit, Vector2>();
                        try
                        {
                            _world.Spells.Request(_hero, slot, on.Position, on.Position, on.Id); Wait(moment); act(); Wait(8);
                            foreach (var u in new[] { _hero, _enemy }) if (!u.IsDead && Of(u) is not { CanAttack: true, CanCast: true, CanMove: true, Targetable: true }) wrong.Add($"{name} at {moment}: {u.Character} still held 8 s later by {Lasting(u)}");
                            Wait(20); foreach (var u in new[] { _hero, _enemy }) ended[u] = u.Position;
                            Settle(); Wait(34);
                        }
                        catch (Exception e) { wrong.Add($"{name} at {moment}: {e.GetType().Name} {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault()}"); break; }
                        void Same(string who, string before, string after) { if (rival is "Twitch") (before, after) = (before.Replace("Stealthed", ""), after.Replace(" HideInShadows", "").Replace("Stealthed", "")); if (champion is "Bowmaster" or "MasterYi" || rival is "MasterYi") (before, after) = (NoLuck(before), NoLuck(after)); if (before != after) wrong.Add($"{name} at {moment}, {who}:\n      {before}\n      {after}"); }
                        foreach (var u in new[] { _hero, _enemy }) if (Vector2.Distance(_world.Nearest(ended[u]), ended[u]) > 60) wrong.Add($"{name} at {moment}: {u.Character} ends in a wall");
                        Same("hero", hero, State(_hero)); Same("enemy", enemy, State(_enemy)); Same("friend", friend, State(_friend));
                        Same("buffs", buffs, Lasting(_hero)); Same("enemy buffs", enemyBuffs, Lasting(_enemy));
                        if (Helpers().Count > others) wrong.Add($"{name} at {moment}: helpers {string.Join(' ', Helpers().Skip(others).Select(u => u.Character))}");
                    }
                check($"{champion} {spell.Name}: nothing is left of it when it is cut off{(rival is null ? "" : $" by {events[0].Name}")}", wrong.Count == 0, wrong.Count == 0 ? "" : $"{wrong.Count}\n    " + string.Join("\n    ", wrong.Take(12)));
            }
    }
}
