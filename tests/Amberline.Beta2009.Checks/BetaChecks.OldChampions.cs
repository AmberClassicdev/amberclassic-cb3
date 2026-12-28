using System.Numerics;
using Amberline.Beta2009;

/// <summary>The six champions that never came out, against the texts of the closed beta 1. Needs their archive beside this program.</summary>
internal sealed partial class BetaChecks
{
    private Unit[] Of(string character) => [.. _world.Units.Where(u => u.Character == character && !u.IsDead)];

    /// <summary>The client shows no button for a spell whose script file it cannot find: HasSpellScript, read by SpellSlotCanBeUpgraded at 0x707700.</summary>
    private void CanBeLearntInTheClient()
    {
        using var pack = System.IO.Compression.ZipFile.OpenRead(Amberline.Beta2009.OldChampions.PackPath);
        var files = pack.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var character in (string[])["48thSlave", "Averdrian", "Plantking", "RobBlackblade", "SpiderQueen", "WaterWizard"])
        {
            Scene(character);
            var bare = Enumerable.Range(0, 4).Select(i => _fighter.Slots[i].Spell?.Name ?? $"slot {i} empty").Where(n => !files.Contains($"DATA/Spells/{n}.luaobj")).ToArray();
            check($"{character}: its four spells have a script file, or the client would not let them be learnt", bare.Length == 0, string.Join(", ", bare));
        }
    }

    public void OldChampions()
    {
        CanBeLearntInTheClient();

        // Tabu
        Scene("48thSlave"); Bare(_friend); Learn(0);
        Of(_friend).AddForever("FlatCritChanceMod", -Of(_friend).CritChance); // a critical blow of 2000 would kill Tabu
        WaitFor(() => Has(_enemy, "Enfeeble"), 1);
        var at = _seen.Hits.Count;
        Hit(_enemy, _hero, 100, from: "DAMAGESOURCE_SPELL");
        Is("Tabu: enemies near deal 15 % less", Dealt(_enemy, _hero, at), 85);
        _enemy.Position = _hero.Position + new Vector2(260, 0); Wait(1);
        Cast(0); Wait(1);
        at = _seen.Hits.Count;
        Hit(_friend, _enemy, 1000); Wait(.2f);
        Is("Tattoo on an enemy: 90 % of what it takes hurts Tabu as well", Dealt(_enemy, _hero, at), 900);
        Is("and it does not go back and forth", _seen.Hits.Skip(at).Count(), 2);
        _hero.Health = _hero.MaxHealth;
        at = _seen.Hits.Count;
        Hit(_friend, _hero, 1000); Wait(.2f);
        Is("Tattoo: 90 % of what Tabu takes hurts the enemy", Dealt(_hero, _enemy, at), 900);
        Wait(20);
        check("Tattoo lasts 20 seconds", !Has(_enemy, "TattooLink") && !Has(_hero, "TattooLink"), "");
        Scene("48thSlave"); Bare(_friend); Learn(0); Cast(0, _friend); Wait(1);
        _friend.Health = 1000; _hero.Health = 1000;
        _world.Spells.Heal(_hero, 500); Wait(.1f);
        Is("Tattoo on an ally: 90 % of a healing goes to the other", _friend.Health - 1000, 450, .05f);
        Scene("48thSlave"); Bare(_friend); Learn(1); _friend.Position = _enemy.Position + new Vector2(50, 0); _friend.Health = 1000; Wait(.1f);
        at = _seen.Hits.Count; Cast(1); Wait(1);
        Is("Circle of the Ancestors: 300 to enemies", Dealt(_hero, _enemy, at), 300);
        Is("and 150 health to friends", _friend.Health - 1000, 150, .1f);
        Scene("48thSlave"); Learn(3, 3); at = _seen.Hits.Count; Cast(3); Wait(8);
        Is("Soul Drain: 150 a second for 3 seconds", Dealt(_hero, _enemy, at), 450);

        // The channel is told to stop on the next turn, and what was going to strike does not.
        Scene("48thSlave"); Learn(3, 3); Cast(3); Wait(1.6f); _enemy.Position = _hero.Position + new Vector2(420, 0); Wait(.2f); at = _seen.Hits.Count; Wait(2);
        Is("Soul Drain breaks when the target is 200 further than its range", Dealt(_hero, _enemy, at), 0);
        Scene("48thSlave", enemy: "Sivir"); Learn(3, 3); Shield(); at = _seen.Hits.Count; Cast(3); Wait(3);
        check("a spell shield stops Soul Drain", Dealt(_hero, _enemy, at) == 0 && !Has(_enemy, "SpellShield"), $"{Dealt(_hero, _enemy, at)}");

        // Averdrian
        Scene("Averdrian"); Bare(_hero); Learn(0); Learn(1); Learn(2); Wait(.5f);
        at = _seen.Hits.Count; Hit(_enemy, _hero, 100, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
        Is("Averdrian: four Spirits take 48 % off", Dealt(_enemy, _hero, at), 52);
        at = _seen.Hits.Count; Cast(0); Wait(1);
        Is("Astral Beam: 270", Dealt(_hero, _enemy, at), 270);
        _enemy.Position = _hero.Position + new Vector2(80, 0); Wait(.1f);
        var speed = _enemy.Speed; at = _seen.Hits.Count; Cast(1); Wait(1);
        Is("Detonate: 280", Dealt(_hero, _enemy, at), 280);
        Is("Detonate slows by 45 %", _enemy.Speed / speed, .55f);
        var power = _fighter.AbilityPower; at = _seen.Hits.Count; Cast(2); Wait(.5f);
        Is("Consume Spirit: 30 ability power", _fighter.AbilityPower - power, 30);
        at = _seen.Hits.Count; Hit(_enemy, _hero, 100, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
        Is("with one Spirit less, 36 %", Dealt(_enemy, _hero, at), 64);
        at = _seen.Hits.Count; Wait(10);
        Is("Consume Spirit: 30 a second, and a fifth of the 30 ability power it gives", Dealt(_hero, _enemy, at), 360, .12f);
        at = _seen.Hits.Count; Cast(0); Wait(1);
        check("Consume Spirit makes his spells stronger", _seen.Hits.Skip(at).Any(h => Near(h.Damage, 270 + .6f * 30, .001f)), string.Join(" ", _seen.Hits.Skip(at).Select(h => h.Damage)));
        Scene("Averdrian", enemy: "Sivir"); Learn(0); Learn(1); Shield(); at = _seen.Hits.Count; Cast(0); Wait(1);
        check("Astral Beam goes through a spell shield and leaves it", Near(Dealt(_hero, _enemy, at), 270) && Has(_enemy, "SpellShield"), $"{Dealt(_hero, _enemy, at)}");
        _enemy.Position = _hero.Position + new Vector2(80, 0); speed = _enemy.Speed; at = _seen.Hits.Count; Cast(1); Wait(1);
        check("a spell shield stops the damage and the slow of Detonate", Dealt(_hero, _enemy, at) == 0 && !Has(_enemy, "DetonateSlow"), $"{Dealt(_hero, _enemy, at)}");
        Scene("Averdrian", enemy: "Judicator"); Learn(0); Learn(1); _world.Spells.GiveBuff(_enemy, _enemy, "Intervention", 5); Wait(.3f); at = _seen.Hits.Count; Cast(1); Wait(1);
        Is("Intervention stops Detonate", Dealt(_hero, _enemy, at), 0);
        at = _seen.Hits.Count; Cast(0); Wait(1);
        Is("but not Astral Beam", Dealt(_hero, _enemy, at), 270);
        Scene("Averdrian"); Learn(1); _enemy.Position = _hero.Position + new Vector2(180, 0); at = _seen.Hits.Count; Cast(1); Wait(1);
        check("Detonate hurts further than 100, and does not slow there", Near(Dealt(_hero, _enemy, at), 280) && !Has(_enemy, "DetonateSlow"), $"{Dealt(_hero, _enemy, at)}");
        Scene("Averdrian"); Learn(3, 3); at = _seen.Hits.Count; Cast(3); Wait(1);
        check("Lockdown holds its target", !Of(_enemy).CanMove, "");
        Wait(6); Is("Lockdown: 115 a second for 5 seconds", Dealt(_hero, _enemy, at), 575);

        Scene("Averdrian", enemy: "Sivir"); Learn(3, 3); Shield(); at = _seen.Hits.Count; Cast(3); Wait(3);
        check("a spell shield stops Lockdown", Dealt(_hero, _enemy, at) == 0 && Of(_enemy).CanMove, $"{Dealt(_hero, _enemy, at)}");
        Scene("Averdrian"); Learn(3, 3); Cast(3); Wait(1.5f); Of(_enemy).Buffs.Single(b => b.Name == "Stun").EndsAt = 0; Wait(.2f); at = _seen.Hits.Count; Wait(3);
        Is("Lockdown ends when something frees the target", Dealt(_hero, _enemy, at), 0);

        // Gavd
        Scene("Plantking"); Wait(9);
        var vines = Of("TestCube").Length;
        check("Gavd: a vine every 2 seconds, four at a time", vines is 4 or 5, $"{vines}");
        at = _seen.Hits.Count; Hit(_friend, _hero, 1); Hit(_enemy, _hero, 1); Wait(.2f);
        Is("Thorns: nothing for who shoots", Dealt(_hero, _enemy, at), 0);
        at = _seen.Hits.Count; Bare(_enemy);
        Learn(0); _enemy.Position = _hero.Position + new Vector2(300, 0); CastAt(0, _hero.Position); Wait(1);
        var ward = Of("Thornspitter").SingleOrDefault();
        check("Thornspitter: 200 health, 2 armor", ward is { MaxHealth: 200, Armor: 2 }, $"{ward?.MaxHealth} {ward?.Armor}");
        Wait(4);
        var thorns = _seen.Hits.Skip(at).Where(h => h.Source == ward && h.Target == _enemy).Select(h => h.Damage).ToArray();
        check("Thornspitter fires thorns of 40, as a minion hurts champions", thorns.Length > 0 && Near(thorns[0], 40 * World.DamageRatio(ward!, _enemy)), string.Join(" ", thorns));
        var life = ward!.Health; Hit(_enemy, ward, 100, "MAGIC_DAMAGE", "DAMAGESOURCE_SPELL");
        Is("Thornspitter is immune to magic", life - ward.Health, 0);
        Wait(27); check("Thornspitter lasts 30 seconds", Of("Thornspitter").Length == 0, "");
        Scene("Plantking"); Learn(1); Wait(3); _enemy.Position = Of("TestCube")[0].Position + new Vector2(30, 0); at = _seen.Hits.Count; CastAt(1, Of("TestCube")[0].Position); Wait(1);
        check("Trapper holds who is near", Has(_enemy, "TrapperRoots") && !Of(_enemy).CanMove, "");
        Wait(5); Is("Trapper: 50 a second for 5 seconds", Dealt(_hero, _enemy, at), 250);
        check("and lets go", !Has(_enemy, "TrapperRoots") && Of(_enemy).CanMove, "");
        Scene("Plantking"); Bare(_friend); Learn(2); Wait(3);
        _friend.Position = _hero.Position - new Vector2(100, 0); // a vine grows up to 150 from him, on any side, and the plant heals 300 around
        CastAt(2, _hero.Position); _friend.Health = 1000; Wait(10);
        Is("Vitalis: 22 every 3 seconds", _friend.Health - 1000, 66);
        Scene("Plantking"); Learn(3, 3); Learn(0); Wait(1); _hero.Health = 100; var before = Of("TestCube").Length; Cast(3); WaitFor(() => Has(_hero, "Entrench"), 2);
        Is("Entrench: 7 vines at once", Of("TestCube").Length - before, 7);
        check("Entrench: he cannot walk", !_fighter.CanMove, "");
        Wait(2.2f); check("Entrench: 50 % of his health a second for 2 seconds", _hero.Health >= _hero.MaxHealth * .99f, $"{_hero.Health:0} of {_hero.MaxHealth:0}");
        CastAt(0, _hero.Position); Wait(.5f);
        check("Entrench: the next Animate takes the vines around too", Of("Thornspitter").Length > 5, $"{Of("Thornspitter").Length} Thornspitters");
        Wait(2); var from = _hero.Position; _world.MoveHero(_hero, _world.Nearest(from + new Vector2(-400, -400))); Wait(2.5f);
        check("Entrench: his plants do not shut him in", _fighter.CanMove && Vector2.Distance(_hero.Position, from) > 350, $"{Vector2.Distance(_hero.Position, from):0} away, {Of("Thornspitter").Length} plants");

        // In a whole game 23 plants healed 30 units every 3 seconds, with a message for each: the client got no ways any more, and everybody stood still on the screen.
        Scene("Plantking"); Learn(3, 3); Learn(2); Wait(1); Cast(3); Wait(3); var gavd = Watch(); CastAt(2, _hero.Position); Wait(9.5f);
        var heals = gavd.Count(s => s.Name == SpellLibrary.Hash("AnimateVitalis_tar") && s.Target == _hero.Id);
        check("many Vitalis show each heal once on each unit", Of("Vitalis").Length > 10 && heals == 3, $"{Of("Vitalis").Length} plants, {heals} times in 9.5 s");

        // Rob Blackblade
        Scene("RobBlackblade"); Learn(0); Learn(1); Learn(2); Learn(3, 3);
        at = _seen.Hits.Count; Cast(0); Wait(1.5f);
        Is("Gutbuster: 175", Dealt(_hero, _enemy, at), 175);
        speed = _hero.Speed; Cast(1); Wait(.5f);
        check("Ambush: he is hidden", _world.Spells.IsHidden(_hero), ""); Is("and 30 % faster", _hero.Speed / speed, 1.3f);
        at = _seen.Hits.Count; Cast(2); Wait(.6f);
        check("Vital Blow from Ambush stuns, and Ambush ends", Has(_enemy, "Stun") && !Has(_enemy, "VitalBlowSleep") && !_world.Spells.IsHidden(_hero), "");
        Is("Vital Blow: 125", Dealt(_hero, _enemy, at), 125);
        Scene("RobBlackblade"); Learn(2); Learn(3, 3);
        Learn(1); Cast(1); Wait(.5f); _world.Spells.GiveBuff(_hero, _hero, "Haste", 1);
        var thing = _world.Spells.IsHidden(_hero); Cast(3); Wait(.5f);
        check("Bravado ends Ambush", thing && !_world.Spells.IsHidden(_hero), "");
        Scene("RobBlackblade"); Learn(2); Learn(3, 3); Cast(2); Wait(.6f); at = _seen.Hits.Count;
        check("Vital Blow in the open puts to sleep", Of(_enemy).Is("Sleep") && !Of(_enemy).CanCast && !Has(_enemy, "Stun"), "");
        _world.AttackWithHero(_hero, _enemy); WaitFor(() => Dealt(_hero, _enemy, at) > 0, 1.5f); Wait(.1f);
        check("and a blow wakes him", !Of(_enemy).Is("Sleep") && Of(_enemy).CanCast, "");
        Cast(3); Wait(.5f); Is("Bravado: every blow is critical", _fighter.CritChance, 1);

        foreach (var (level, more) in new[] { (2, 0f), (3, .2f), (18, .8f) })
        {
            Scene("RobBlackblade", level); var with = _fighter.ManaRegen; Scene("SpiderQueen", level); var hers = _fighter["PercentMPRegenMod"];
            Is($"Liberate on level {level}: the numbers of his file, as mana regeneration", Of(_hero)["PercentMPRegenMod"], more); check("which are those of Priscilla", with > 0 && Near(hers, more), $"{hers}");
        }

        // Priscilla
        foreach (var (rank, range) in new[] { (1, 80), (3, 170), (5, 260) })
        {
            Scene("SpiderQueen", apart: 1000); Learn(0, rank);
            var home = _hero.Position; CastAt(0, home + new Vector2(range - 10, 0)); Wait(.8f);
            var near = _fighter.Slots[0].ReadyAt > _world.Time && Vector2.Distance(_hero.Position, home) < 1;
            Scene("SpiderQueen", apart: 1000); Learn(0, rank); home = _hero.Position; CastAt(0, home + new Vector2(range + 60, 0)); Wait(1.5f);
            check($"Ensnare on level {rank}: {range} far, and she walks there from further", near && Vector2.Distance(_hero.Position, home) is > 30 and < 90, $"{near} {Vector2.Distance(_hero.Position, home):0}");
        }
        Scene("SpiderQueen", apart: 250); Learn(0); Learn(1); at = _seen.Hits.Count; var start = _enemy.Position; Cast(0); WaitFor(() => Has(_enemy, "EnsnareNet"), 2);
        check("Ensnare holds who is in the web", !Of(_enemy).CanMove, ""); Wait(.6f);
        var part = Dealt(_hero, _enemy, at); Wait(1);
        Is("Ensnare: 1.25 for each unit of the way", Dealt(_hero, _enemy, at), 1.25f * Vector2.Distance(start, _enemy.Position), .03f);
        check("and it falls while she drags", part > 0 && part < Dealt(_hero, _enemy, at) * .9f, $"{part:0} of {Dealt(_hero, _enemy, at):0}");
        check("Ensnare brings the target back", Vector2.Distance(_hero.Position, _enemy.Position) < 120, $"{Vector2.Distance(_hero.Position, _enemy.Position):0} away");
        Cast(1); WaitFor(() => Has(_hero, "InjectSpiderlings"), 2); speed = _enemy.Speed;
        for (var i = 0; i < 6; i++) Hit(_hero, _enemy, 1);
        Wait(.2f); Is("Inject Spiderlings: slows by 10 % and 4 % for each of five", _enemy.Speed / speed, .7f);
        Kill(_hero, _enemy); Wait(.5f);
        var spiders = Of("SpiderPet");
        check("five Spiderlings come out, of 340 health and 20 damage", spiders.Length == 5 && spiders.All(s => s is { MaxHealth: 340, AttackDamage: 20, Armor: 0 } && s.Team == _hero.Team), string.Join(", ", spiders.Select(s => $"{s.MaxHealth:0} {s.AttackDamage:0} {s.Armor:0}")));
        Scene("SpiderQueen"); Learn(2); Learn(3, 3); _hero.Health = 300; Hit(_hero, _enemy, 1000); Wait(.1f);
        Is("Thirst: 30 % of the damage", _hero.Health - 300, 300, .03f);
        at = _seen.Hits.Count; Cast(3); Wait(4);
        Is("Corpsemaker: 40 every quarter of a second for 2.75 seconds", Dealt(_hero, _enemy, at), 440);

        Scene("SpiderQueen"); Learn(3, 3); Cast(3); Wait(1); Of(_enemy).Buffs.Single(b => b.Name == "Stun").EndsAt = 0; Wait(.1f); at = _seen.Hits.Count; Wait(2);
        Is("Corpsemaker ends when something frees the target", Dealt(_hero, _enemy, at), 0);

        // Well
        Scene("WaterWizard", 1); var mana = Of(_friend).ManaRegen; _friend.Position = _hero.Position + new Vector2(0, 100); Wait(1);
        Is("Soothing Aura: nothing on level 1", Of(_friend).ManaRegen - mana, 0);
        Scene("WaterWizard", 12, apart: 500); Learn(0); Learn(1); mana = Of(_friend).ManaRegen;
        _friend.Position = _hero.Position + new Vector2(-1000, 0); Wait(2); var far = Of(_friend).ManaRegen;
        Is("Soothing Aura: .9 more mana a second on level 12", mana - far, .9f, .05f);
        CastAt(0, _hero.Position + new Vector2(200, 0)); Wait(1.5f);
        var elemental = Of("Seahorse").SingleOrDefault();
        check("a Water Elemental comes, on level 12 of 902 health, 69 damage and 29 armor", elemental is { MaxHealth: 902, Health: 902, AttackDamage: 69, Armor: > 29.2f and < 29.3f }, $"{elemental?.Health} of {elemental?.MaxHealth}, {elemental?.AttackDamage}");
        elemental!.Position = _hero.Position + new Vector2(200, 0); at = _seen.Hits.Count; Cast(1); Wait(4);
        var waves = _seen.Hits.Skip(at).Where(h => h.Source == _hero && h.Target == _enemy).Select(h => h.Damage).ToArray();
        check("Crushing Wave: 270, and 270 again from the elemental it touches", waves is [> 269 and < 271, > 269 and < 271], string.Join(" ", waves));
        Wait(29); check("the elemental lasts 30 seconds", Of("Seahorse").Length == 0, string.Join(" ", Of("Seahorse").Select(s => $"{s.Position} {s.IsDead}")));
        Scene("WaterWizard"); Learn(2); at = _seen.Hits.Count; CastAt(2, _enemy.Position + new Vector2(0, 60)); Wait(7);
        Is("Vortex: 55 a second for 4 seconds", Dealt(_hero, _enemy, at), 220);
        Scene("WaterWizard"); Learn(3, 3); mana = Of(_friend).ManaRegen; var health = Of(_friend).HealthRegen; power = _fighter.AbilityPower;
        _friend.Position = _world.Nearest(new(2000, 2000)); Cast(3); Wait(1);
        Is("Torrent: 30 health a second for a friend far away", Of(_friend).HealthRegen - health, 30); Is("and mana", Of(_friend).ManaRegen - mana, 30, .05f);
        Is("Torrent: 40 ability power", _fighter.AbilityPower - power, 40);

        // These looks go on for 10 seconds or an hour in their files, bound to both champions wherever they go: in a whole game, the beam of Averdrian followed him home.
        foreach (var (champion, slot, effect, most) in new[] { ("48thSlave", 3, "SoulDrain_cas", 3.2f), ("48thSlave", 3, "SoulDrain_tar", 3.2f), ("Averdrian", 0, "AstralBeam_cas", 1.2f), ("Averdrian", 3, "Lockdown_cas", 5.2f), ("Averdrian", 3, "Lockdown_cas2", 5.2f), ("WaterWizard", 3, "Torrent_cas", 15.2f) })
        {
            Scene(champion); Learn(slot, slot == 3 ? 3 : 5); var shown = Watch(); Cast(slot); Wait(17);
            var looks = shown.Where(s => s.Name == SpellLibrary.Hash(effect)).ToArray();
            check($"{effect} is shown once and taken away", looks.Length == 1 && looks[0].EndedAt - looks[0].At is > .4f and var time && time < most, $"{looks.Length} times, {string.Join(' ', looks.Select(l => l.EndedAt - l.At))} s");
        }
    }

    /// <summary>The Spell Shield of Sivir, up on the enemy.</summary>
    private void Shield()
    {
        Bare(_enemy);
        _world.Spells.GiveBuff(_enemy, _enemy, "SpellShield", 8);
        Wait(.2f);
    }
}
