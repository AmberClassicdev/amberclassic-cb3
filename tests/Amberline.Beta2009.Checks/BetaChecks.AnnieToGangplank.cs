using System.Numerics;
using Amberline.Beta2009;

internal sealed partial class BetaChecks
{
    /// <summary>What the scripts of 1.0.0.132 do better for spells that work as in the beta, from Annie to Gangplank.</summary>
    public void Newer()
    {
        void Theirs(int slot, Unit at, int rank = 5)
        {
            _world.Spells.RaiseTo(_enemy, 18); for (var i = 0; i < rank; i++) _world.Spells.Upgrade(_enemy, slot);
            Of(_enemy).AddForever("FlatMPPoolMod", 3000); Wait(.6f); _world.Spells.Request(_enemy, slot, at.Position, at.Position + new Vector2(1, 0), at.Id);
        }
        var aside = new Vector2(0, 1);

        // Black Shield keeps off what holds and slows, not what a spell only counts with.
        foreach (var (champion, slot, wanted) in new[] { ("Bowmaster", 1, 1), ("DarkChampion", 2, 0), ("MasterYi", 0, 0) })
        {
            float[] left = [0, 0]; var blows = 0;
            for (var shielded = 0; shielded < 2; shielded++)
            {
                Scene(champion, enemy: "FallenAngel"); Learn(slot); if (shielded == 1) { Theirs(2, _enemy); Bare(_enemy); Wait(.6f); }
                var from = _seen.Hits.Count; Cast(slot); Wait(1); _world.StopHero(_hero); Wait(1);
                blows = _seen.Hits.Skip(from).Count(h => h.Source == _hero && h.Target == _enemy && h.Damage > 0); left[shielded] = Dealt(_hero, _enemy, from);
            }
            check($"{champion}: one blow on who has Black Shield", champion == "Bowmaster" ? blows == wanted && Near(left[1], left[0]) : left[1] < left[0], $"{left[0]:0} without it, {left[1]:0} with it, {blows} blows");
        }
        {
            Scene("Permission", enemy: "FallenAngel"); Learn(0); Theirs(2, _enemy); Bare(_enemy); Wait(.6f); var power = _fighter.AbilityPower;
            _enemy.Health = 100; Hit(_friend, _enemy, 450, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL"); Cast(0); Wait(1.5f);
            check("Veigar: a kill through what is left of Black Shield counts", _enemy.IsDead && _fighter.AbilityPower > power, $"dead {_enemy.IsDead}, power {power:0} then {_fighter.AbilityPower:0}");
        }
        {
            Scene("Cryophoenix"); Learn(0); Cast(0); Wait(.1f); _world.Spells.GiveBuff(_hero, _enemy, "Stun", 1); Wait(1.2f);
            var first = Dealt(_hero, _enemy, 0); Wait(16); Refresh(); var from = _seen.Hits.Count; Cast(0); Wait(1.5f);
            check("Anivia: stunned in the gesture of Flash Frost, it leaves all the same, and she can cast it again", first > 0 && Dealt(_hero, _enemy, from) > 0, $"{first:0}, then {Dealt(_hero, _enemy, from):0}");
        }

        // Before 1.0.0.86 the percentage is ignored first, then the flat part: 100 armor, 40 % and 20 leave 40.
        foreach (var (kind, type) in new[] { ("Armor", "PHYSICAL_DAMAGE"), ("Magic", "MAGIC_DAMAGE") })
        {
            Scene("Bowmaster"); Bare(_enemy); Of(_enemy).AddForever(kind == "Armor" ? "FlatArmorMod" : "FlatSpellBlockMod", 100);
            _fighter.AddForever($"Percent{kind}PenetrationMod", .4f); _fighter.AddForever($"Flat{kind}PenetrationMod", 20); Wait(.3f);
            var from = _seen.Hits.Count; Hit(_hero, _enemy, 140, type, "DAMAGESOURCE_SPELL");
            Is($"{kind}: what is ignored of 100, the percentage first", Dealt(_hero, _enemy, from), 100);
        }
        // Up to 1.0.0.63 these four show who casts them, wherever that is.
        foreach (var (champion, slot, shows) in new[] { ("Bowmaster", 3, true), ("CardMaster", 3, true), ("Pirate", 3, true), ("Lich", 3, true), ("Bowmaster", 1, false) })
        {
            Scene(champion); Learn(slot, 3); _enemy.Position = _world.SpawnOf(_enemy.Team); Wait(3); var before = _hero.IsSeenBy(_enemy.Team);
            CastAt(slot, _hero.Position + new Vector2(300, 0)); Wait(.3f); var during = _hero.IsSeenBy(_enemy.Team); Wait(4);
            check($"{champion} {slot}: {(shows ? "shows" : "does not show")} its caster to the enemies", !before && during == shows && !_hero.IsSeenBy(_enemy.Team), $"{before}, {during}, {_hero.IsSeenBy(_enemy.Team)}");
        }
        {
            Scene("Cryophoenix"); Wait(2); Hit(_enemy, _hero, 10); var heard = _enemy.Threat.Until > _world.Time; Wait(3); Kill(_enemy, _hero); Wait(3);
            var egg = Has(_hero, "Rebirth"); Hit(_enemy, _hero, 10); check("Anivia: nobody comes to help the egg", heard && egg && _enemy.Threat.Until <= _world.Time, $"{heard}, {egg}, {_enemy.Threat.Until - _world.Time:0.0}");
        }
        // Intervention only keeps from damage, says its text: who has it can be thrown and held.
        foreach (var (guard, slot, keeps) in new[] { ("FallenAngel", 2, true), ("Judicator", 1, false) })
            foreach (var (champion, push) in new[] { ("Minotaur", 0), ("Minotaur", 1), ("ChemicalMan", 2), ("Tristana", 3), ("GreenTerror", 0), ("Bowmaster", 3), ("GemKnight", 2), ("FiddleSticks", 0), ("Armordillo", 2), ("Wolfman", 3) })
            {
                var moved = new float[2]; var held = new bool[2];
                for (var guarded = 0; guarded < 2; guarded++)
                {
                    Scene(champion, enemy: guard, apart: 120); Learn(push); if (guarded == 1) { Theirs(slot, _enemy); Wait(.6f); }
                    var at = _enemy.Position; Cast(push);
                    for (var t = 0; t < 45; t++) { _world.Update(); moved[guarded] = Math.Max(moved[guarded], Vector2.Distance(at, _enemy.Position)); held[guarded] |= !Of(_enemy).CanMove || Of(_enemy).IsLed; }
                }
                check($"{champion} {push}: {(keeps ? "neither moves nor holds" : "holds")} who has the shield of {guard}", keeps ? moved[1] < 5 && !held[1] : held[1], $"moved {moved[0]:0} without, {moved[1]:0} with; held {held[0]}, {held[1]}");
            }

        // A charge is on its way for almost half a second, and who is charged goes on walking.
        foreach (var way in new[] { new Vector2(1, 0), aside })
        {
            Scene("Minotaur", apart: 600); Learn(1); _enemy.Position = _hero.Position + new Vector2(600, 0); Of(_enemy).AddForever("FlatMovementSpeedMod", 150); Wait(.1f);
            var from = _seen.Hits.Count; _world.MoveHero(_enemy, _enemy.Position + way * 900); Wait(.2f); Cast(1); Wait(1.2f);
            check($"Alistar: Headbutt hits who walks {(way == aside ? "aside" : "away")}", Dealt(_hero, _enemy, from) > 0, $"{Dealt(_hero, _enemy, from):0}, {Vector2.Distance(_hero.Position, _enemy.Position):0} apart");
        }
        foreach (var way in new[] { new Vector2(1, 0), aside })
        {
            Scene("Armsmaster", apart: 600); Learn(1); Of(_enemy).AddForever("FlatMovementSpeedMod", 150); Wait(.1f);
            var from = _seen.Hits.Count; _world.MoveHero(_enemy, _enemy.Position + way * 900); Wait(.2f); Cast(1); var at = _world.Time;
            WaitFor(() => _hero.ThrowSpeed > 0, 1); WaitFor(() => _hero.ThrowSpeed <= 0, 2); var down = _world.Time - at;
            WaitFor(() => Dealt(_hero, _enemy, from) > 0, 1); var hit = _world.Time - at;
            check($"Jax: Leap Strike hits who walks {(way == aside ? "aside" : "away")}, as he lands", Dealt(_hero, _enemy, from) > 0 && MathF.Abs(hit - down) < .3f, $"{Dealt(_hero, _enemy, from):0}, down after {down:0.00}, hit after {hit:0.00}");
        }
        foreach (var (champion, slot) in new[] { ("DarkChampion", 2), ("MasterYi", 0) })
        {
            Scene(champion, enemy: "FallenAngel", apart: 500); Learn(slot); Theirs(0, _hero); WaitFor(() => !_fighter.CanMove, 2);
            var start = _hero.Position; var snared = !_fighter.CanMove; Cast(slot); Wait(.8f);
            check($"{champion}: no leap out of Dark Binding", snared && Vector2.Distance(start, _hero.Position) < 5 && _fighter.Slots[slot].ReadyAt <= _world.Time, $"{snared}, {Vector2.Distance(start, _hero.Position):0} away");
        }
        {
            Scene("Armsmaster", apart: 600); Learn(1); _world.AttackWithHero(_hero, _enemy); Wait(.1f); Cast(1); WaitFor(() => _hero.ThrowSpeed > 0, 1);
            var air = _seen.Attacks.Count; WaitFor(() => _hero.ThrowSpeed <= 0, 2);
            check("Jax: no attack begins in the air", _seen.Attacks.Count == air, $"{_seen.Attacks.Count - air}");
        }
        {
            Scene("CardMaster", enemy: "GemKnight", apart: 400); Learn(2); var goal = _hero.Position + new Vector2(-900, 900); CastAt(2, goal); Wait(.5f); Theirs(2, _hero); Wait(5);
            check("Twisted Fate: a stun ends Gate", Vector2.Distance(_hero.Position, goal) > 500, $"{Vector2.Distance(_hero.Position, goal):0} away");
            Scene("CardMaster", enemy: "GemKnight", apart: 400); Learn(2); Learn(3, 3); goal = _hero.Position + new Vector2(-900, 900); Cast(3, _hero); Wait(.6f);
            CastAt(2, goal); _world.Spells.RaiseTo(_enemy, 18); for (var i = 0; i < 5; i++) _world.Spells.Upgrade(_enemy, 2); Of(_enemy).AddForever("FlatMPPoolMod", 3000);
            WaitFor(() => Has(_hero, "Gate"), 2); _world.Spells.Request(_enemy, 2, _hero.Position, _hero.Position, _hero.Id); Wait(4);
            check("Twisted Fate: a stun ends the short Gate of Destiny too", Vector2.Distance(_hero.Position, goal) > 500, $"{Vector2.Distance(_hero.Position, goal):0} away, {string.Join(" ", _fighter.Buffs.Select(b => b.Name))}");
        }
        {
            Scene("FallenAngel", apart: 300); Learn(3, 3); Cast(3, _hero); WaitFor(() => Has(_enemy, "SoulShackles"), 2); Wait(1); var from = _seen.Hits.Count;
            _world.Spells.SetSummonerSpells(_enemy, "SummonerBoost", null); _world.Spells.Request(_enemy, Fighter.SummonerSlots, _enemy.Position, _enemy.Position, _enemy.Id); Wait(.5f);
            check("Morgana: shackles taken off before their time neither hurt nor stun", Dealt(_hero, _enemy, from) == 0 && Of(_enemy).CanMove, $"{Dealt(_hero, _enemy, from):0}, {string.Join(" ", Of(_enemy).Buffs.Select(b => b.Name))}");
        }
        {
            var lost = new List<string>();
            foreach (var champion in Catalog.Champions.Select(c => c.Skin).Where(c => c is not ("Chronokeeper" or "Cryophoenix"))) // Anivia becomes an egg
            {
                Scene(champion, friend: "Chronokeeper", apart: 2500); foreach (var slot in new[] { 0, 1, 2, 3 }) Learn(slot, 1);
                _world.Spells.RaiseTo(_friend, 18); _world.Spells.Upgrade(_friend, 3); Wait(12);
                var before = _fighter.Buffs.Where(b => !b.Removed && b.EndsAt > _world.Time + 1000).Select(b => b.Name).ToList();
                _world.Spells.Request(_friend, 3, _hero.Position, _hero.Position, _hero.Id); WaitFor(() => Has(_hero, "ChronoShift"), 2); Kill(_enemy, _hero); Wait(12);
                if (_hero.IsDead) lost.Add($"{champion} is dead");
                else lost.AddRange(before.Where(b => !Has(_hero, b)).Select(b => $"{champion} {b}"));
            }
            check("who comes back with Chrono Shift keeps his passive", lost.Count == 0, string.Join(", ", lost));
            Scene("Lich", friend: "Chronokeeper", apart: 2500); Learn(2); _world.Spells.RaiseTo(_friend, 18); _world.Spells.Upgrade(_friend, 3); Cast(2, _hero); Wait(1); var burned = Has(_hero, "Defile");
            _world.Spells.Request(_friend, 3, _hero.Position, _hero.Position, _hero.Id); WaitFor(() => Has(_hero, "ChronoShift"), 2); Kill(_enemy, _hero); Wait(1);
            check("Karthus: Chrono Shift puts Defile out, as its file of the beta says", burned && !Has(_hero, "Defile"), "");
        }
        {
            Scene("Cryophoenix"); Wait(1); Hit(_enemy, _hero, _hero.Health + 500); Wait(.3f);
            check("Anivia: the blow that fells her from full health leaves the egg whole", Has(_hero, "Rebirth") && _hero.Health > _hero.MaxHealth - 5, $"{_hero.Health:0} of {_hero.MaxHealth:0}");
        }
        {
            Scene("Cryophoenix"); _hero.Health = 100; Hit(_enemy, _hero, 1e6f); Hit(_enemy, _hero, 1e6f); Hit(_friend, _enemy, 1); Wait(1);
            check("Anivia: two blows at once do not break the egg", !_hero.IsDead, $"{_hero.Health:0}");
        }
        {
            Scene("MasterYi", apart: 500); Learn(0); var from = _seen.Hits.Count; Cast(0); WaitFor(() => Has(_hero, "AlphaStrike"), 2); WaitFor(() => !Has(_hero, "AlphaStrike"), 4); Wait(.2f);
            var attacks = _seen.Attacks.Count; Wait(1.2f);
            check("Master Yi: attacks the champion he struck", _seen.Attacks.Count > attacks, $"{_seen.Attacks.Count - attacks}, {Vector2.Distance(_hero.Position, _enemy.Position):0} away, {_hero.Order}");
        }
        {
            Scene("Lich", enemy: "GemKnight", apart: 400); Learn(3, 3); Theirs(2, _friend); Wait(12); Cast(3, _hero); WaitFor(() => Has(_enemy, "FallenOneTarget"), 2); var marked = Has(_enemy, "FallenOneTarget");
            var from = _seen.Hits.Count; _world.Spells.Request(_enemy, 2, _hero.Position, _hero.Position, _hero.Id); Wait(1.5f); var held = _world.Spells.IsCasting(_hero); var left = Has(_enemy, "FallenOneTarget"); Wait(3);
            check("Karthus: a stun ends Requiem, and its marks with it", marked && !held && !left && Dealt(_hero, _enemy, from) == 0, $"{marked}, holds {held}, mark {left}, {Dealt(_hero, _enemy, from):0} damage");
        }
        {
            Scene("DarkChampion", apart: 300); Learn(2); var from = _seen.Hits.Count; var start = _hero.Position; CastAt(2, start + new Vector2(600, 0)); Wait(1.5f);
            check("Tryndamere: Slash hurts who stands in the way", Dealt(_hero, _enemy, from) > 0, $"{Dealt(_hero, _enemy, from):0}, {Vector2.Distance(start, _hero.Position):0} away");
        }
        foreach (var (what, others, dying) in new[] { ("alone", 0, -1), ("four", 3, -1), ("the first one dies on the way", 3, 0), ("the second one dies on the way", 3, 1) })
        {
            Scene("MasterYi", apart: 500); Learn(0); List<Unit> struck = [_enemy];
            for (var i = 0; i < others; i++) { var more = _world.AddHero(Team.Chaos, "Annie"); more.Position = _enemy.Position + new Vector2(120 * i, 200); struck.Add(more); }
            Wait(.5f); foreach (var unit in struck.Skip(1)) Bare(unit); Wait(.3f);
            var from = _seen.Hits.Count; var start = _hero.Position; Cast(0); WaitFor(() => Has(_hero, "AlphaStrike") && Of(_hero).Is("NoRender"), 3);
            if (dying >= 0) Kill(_friend, struck[dying]); var gone = _world.Time; WaitFor(() => !Has(_hero, "AlphaStrike"), 6); gone = _world.Time - gone; Wait(.3f);
            var hurt = struck.Count(u => Dealt(_hero, u, from) > 0);
            check($"Master Yi, Alpha Strike, {what}: all are struck, he is back and free, and so are they", hurt == struck.Count - (dying >= 0 ? 1 : 0) && gone < 2.5f && _fighter.CanMove && !Of(_hero).Is("NoRender")
                && struck.Where(u => !u.IsDead).All(u => Of(u).CanMove && _world.Spells.MayBeTarget(u)), $"{hurt} struck, gone {gone:0.00} s, moves {_fighter.CanMove}, {Vector2.Distance(start, _hero.Position):0} from the start");
        }
        // A missile goes 40 or so in one step, and who walks towards it goes 10 in the same time: it must not find itself behind him without having touched him.
        foreach (var (champion, slot) in new[] { ("FallenAngel", 0), ("SadMummy", 0), ("Bowmaster", 1), ("Bowmaster", 3), ("CardMaster", 0), ("Sivir", 0), ("Cryophoenix", 0) })
        {
            var missed = 0; const int tries = 16;
            for (var i = 0; i < tries; i++)
            {
                Scene(champion, apart: 650 + i * 3); Learn(slot, slot == 3 ? 3 : 5); Of(_enemy).AddForever("FlatMovementSpeedMod", 100); Wait(.3f);
                var from = _seen.Hits.Count; _world.MoveHero(_enemy, _hero.Position - new Vector2(400, 0)); CastAt(slot, _enemy.Position); Wait(1.6f);
                if (Dealt(_hero, _enemy, from) <= 0) missed++;
            }
            check($"{champion}, spell {slot + 1}: hits who walks straight towards it", missed == 0, $"{missed} missed of {tries}");
        }
        // Two close to each other are passed in the same step.
        foreach (var champion in new[] { "FallenAngel", "SadMummy" })
        {
            var wrong = 0; const int tries = 10;
            for (var i = 0; i < tries; i++)
            {
                Scene(champion, apart: 520 + i * 4); Learn(0); var near = _world.AddHero(Team.Chaos, "Bowmaster"); near.Position = _enemy.Position - new Vector2(12, 0); Wait(.3f); Bare(near); Wait(.3f);
                near.Position = _enemy.Position - new Vector2(12, 0); var from = _seen.Hits.Count; CastAt(0, _enemy.Position); Wait(1.2f);
                if (Dealt(_hero, near, from) <= 0 || Dealt(_hero, _enemy, from) > 0) wrong++;
            }
            check($"{champion}, spell 1: hits the first of two who stand close together", wrong == 0, $"{wrong} wrong of {tries}");
        }
        {
            Scene("Chronokeeper", apart: 400); Learn(0); Cast(0); WaitFor(() => Has(_enemy, "TimeBomb"), 2); var near = _world.AddHero(Team.Chaos, "Bowmaster"); near.Position = _enemy.Position + new Vector2(150, 0); Wait(.5f);
            var from = _seen.Hits.Count; Kill(_friend, _enemy); Wait(.3f);
            check("Zilean: the bomb goes off when its bearer dies", Dealt(_hero, near, from) > 0, $"{Dealt(_hero, near, from):0}");
        }
        {
        }
    }
}
