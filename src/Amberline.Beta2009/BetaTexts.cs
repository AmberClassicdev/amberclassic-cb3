namespace Amberline.Beta2009;

/// <summary>
/// The scripts come from the live game of September 2009, the numbers from the beta. Where the beta's own text of a spell says something else
/// than the script does, the script is changed here to do what the text says. Every change names its source: the text of the beta, a number of the
/// beta's spell file, or a guess where neither says enough. The conditions of Triumphant Roar and Tantrum, which the beta
/// had in place of a cooldown, are in <see cref="Charge"/>.
/// </summary>
internal static class BetaTexts
{
    /// <summary>What must happen before a spell can be cast: a number of hits suffered, or enemy deaths nearby. Zero for the other spells.</summary>
    public static int Charge(Spell spell, int level) => spell.Name.ToLowerInvariant() switch
    {
        "tantrum" => (int)spell.Data.Number($"SpellData*Effect2Level{level}Amount"),
        "triumphantroar" => 1,
        _ => 0,
    };

    // Where a change comes from.
    private const string Text = "the beta's text", File = "the beta's spell file", Guess = "a guess";

    // The patch notes that came after the beta, 0.9.22.16 (2 September 2009), 0.9.25.21 (19 September) and 0.9.25.24 (29 September), as copied by
    // the wikis: what they say was changed was still the old way in the beta. 0.9.22.15 and before are already in it.
    private const string Later = "the patch notes after the beta", Earlier = "the patch notes before the beta", Film = "measured on a film of 2009",
        Newer = "the script of 1.0.0.132, deduced";

    /// <summary>Changes a script in place and returns what was changed, for the record. "NOT FOUND" marks a change that fits nothing in the script.</summary>
    public static IReadOnlyList<string> Apply(Script script, Func<string, Script?> other)
    {
        var done = new List<string>();
        switch (script.Name.ToLowerInvariant())
        {
            // Masteries: the script rounds, "3.33/6.66/10%" and the like are in the texts.
            case "talent103": Put("Math", "DestVar=CriticalMod", "Src1Value", .02f / 3, Text); break;
            case "talent104": Put("IncStat", "", "DeltaByLevel", By(.0333f, .0667f, .1f), Text); break;
            case "talent134": Put("IncStat", "", "DeltaByLevel", By(-.0333f, -.0667f, -.1f), Text); break;
            // "[text not copied]". September gives 2 % at each rank.
            case "talent111":
                foreach (var part in new[] { "AbilityPower", "AttackSpeed" })
                    Before("Math", $"DestVar={part}Bonus2", "a third of 2 % for each rank", Text, Block("Math", ("DestVar", "ShareOfRank"), ("Src2Var", "TalentLevel"), ("Src1Value", .02f / 3), ("Src2Value", 0f), ("MathOp", Name("MO_MULTIPLY"))));
                foreach (var part in new[] { "AbilityPower", "AttackSpeed" }) Put("Math", $"DestVar={part}Bonus2", "Src1Var", "ShareOfRank", Text);
                break;

            // Turrets. 0.9.22.16: "[text not copied]" So before it these 20 % and 15 came with the first allied champion near: 0.8.21.110 names an armor of 20
            // for one champion, which is this 15 and the 5 that each champion gives.
            case "turretassistmanager":
                Cut("SpellBuffAdd", "BuffName=PersonalTurretAssistBonus", "the 20 % attack speed and 15 armor of a turret that is alone", Later);
                Before("SpellBuffAdd", "BuffName=IndividualTurretAssistBonus", "they come with the first allied champion near", Later, Block("SpellBuffAdd", ("TargetVar", "Owner"), ("AttackerVar", "Owner"),
                    ("BuffName", "PersonalTurretAssistBonus"), ("BuffAddType", Name("BUFF_RENEW_EXISTING")), ("BuffType", Name("BUFF_Internal")), ("MaxStack", 1f), ("NumberStacks", 1f), ("Duration", 2f),
                    ("BuffVarsTable", "NextBuffVars"), ("TickRate", 0f)));
                // Counted anew each second. Bonuses of one second, given each second, sometimes stay on top of the last ones and sometimes are missing for a while.
                Put("SpellBuffAdd", "BuffName=IndividualTurretAssistBonus", "Duration", 2f, Guess);
                Before("ForEachUnitInTargetArea", "", "each champion near counts once", Guess, [.. new[] { "PersonalTurretAssistBonus", "IndividualTurretAssistBonus" }.Select(bonus =>
                    Block("SpellBuffRemoveStacks", ("TargetVar", "Owner"), ("AttackerVar", "Owner"), ("BuffName", bonus), ("NumStacks", 0f)))]);
                break;
            // 0.9.22.16: "[text not copied]"
            case "charscriptorderturretnormal" or "charscriptchaosturretworm": Put("SpellBuffAdd", "BuffName=TurretBonus", "Duration", 600.1f, Later); break;
            // Two games of September 2009 on film show an inner turret with one step more than this wait gives: 227 damage at 12:45 and 237 at 14:04.
            // Why is not known, so the wait is a minute shorter and the number of steps stays.
            case "charscriptorderturretnormal2" or "charscriptchaosturretworm2": Put("SpellBuffAdd", "BuffName=TurretPreBonus", "Duration", 360f, Film); break;
            case "charscriptorderturretdragon" or "charscriptchaosturretgiant": Put("SpellBuffAdd", "BuffName=TurretPreBonus", "Duration", 900f, Film); break;

            // Spells of the summoner: these scripts hold their own cooldown, used when a mastery shortens it.
            case "summonerboost":
                Rest(120);
                Before("DispellNegativeBuffs", "", "Cleanse saves from Requiem", Later, Block("SpellBuffRemove", ("TargetVar", "Owner"), ("AttackerVar", "Nothing"), ("BuffName", "FallenOneTarget")));
                break;
            // "[text not copied]", with the mastery "[text not copied]". The notes of 7 August 2009: "Sight range reduced to 1800 from 2000", "[text not copied]". September lights
            // a place for 6 seconds, 1400 wide and over the walls. In the client only what a unit sees stops at walls, so the ward is a unit here, the one of Vision Ward;
            // that it can be found and killed like that one is deduced.
            case "summonerclairvoyance":
                Rest(120);
                Cut("Math", "Src2Var=BoostCooldownBonus", "Willpower shortens Cleanse, not this", Text);
                Put("SetVarInTable", "DestVar=Duration", "SrcValue", 360f, Text);
                Put("If", "Src1Var=ClairvoyanceDurationBonus", "Value2", 30f, Text);
                Before("AddPosPerceptionBubble", "", "a ward stands there, and sees hidden units for 30 seconds with the mastery", Text,
                    Block("SpawnMinion", ("Name", "SightWard"), ("Skin", "SightWard"), ("AiScript", "idle.lua"), ("PosVar", "TargetPos"), ("TeamVar", "TeamID"), ("Stunned", true), ("Rooted", true), ("DestVar", "Ward")),
                    Block("ApplyStealth", ("AttackerVar", "Attacker"), ("TargetVar", "Ward"), ("DurationVar", "Duration")),
                    If("If", [Block("AddUnitPerceptionBubble", ("TeamVar", "TeamID"), ("TargetVar", "Ward"), ("Duration", 30f), ("RevealSteath", true))],
                        ("Src1Var", "ClairvoyanceDurationBonus"), ("Src1VarTable", "AvatarVars"), ("Value2", 30f), ("CompareOp", Name("CO_EQUAL"))));
                Kind("AddPosPerceptionBubble", "AddUnitPerceptionBubble", Earlier);
                Put("AddUnitPerceptionBubble", "", "TargetVar", "Ward", Earlier);
                Put("AddUnitPerceptionBubble", "", "Radius", 1800f, Earlier);
                foreach (var (key, value) in new (string, object?)[] { ("TargetVar", "Ward"), ("Duration", null), ("DurationVar", "Duration") }) Put("SpellBuffAdd", "", key, value, Text);
                Before("RemovePerceptionBubble", "", "the ward ends with its time", Text, Block("ApplyDamage", ("AttackerVar", "Owner"), ("TargetVar", "Owner"), ("Damage", 5000f), ("DamageType", Name("TRUE_DAMAGE")),
                    ("SourceDamageType", Name("DAMAGESOURCE_INTERNALRAW")), ("PercentOfAttack", 1f)));
                break;
            case "talent122":
                Put("SetVarInTable", "DestVar=ClairvoyanceDurationBonus", "SrcValue", 30f, Text);
                Cut("SetVarInTable", "DestVar=ClairvoyanceCooldownBonus", "the shorter cooldown", Text);
                break;
            // Preservation: "for 90 seconds".
            case "summonerrevive": Put("SpellBuffAdd", "BuffName=ReviveMarker", "Duration", 90f, Text); break;
            case "summonerfortify": Rest(330); break;
            case "summonerpromote": Rest(270); break;
            case "summonerteleport": Rest(240); break;

            // Annie: "[text not copied]". September: every melee attacker, minions too.
            case "moltenshield": Wrap("If", "Src1Var=Attacker;CompareOp=CO_IS_MELEE", IsHero("Attacker"), "only champions are hurt", Text); break;

            // Twisted Fate
            // Wild Cards keep their 60/110/160/210/260: 0.9.22.9, before the beta, brought them down from the 60/120/180/240/300 that its text still says.
            case "destiny": Put("SpellBuffAdd", "", "DurationByLevel", By(5, 7, 9), Text); break;
            // The text of the beta gives no share of ability power for the cards.
            case "redcardattack" or "goldcardattack": Put("ApplyDamage", "SourceDamageType=DAMAGESOURCE_PROC", "SpellDamageRatio", 0f, Text); break;
            case "pickacard": PickTheCard(); break;
            case "bluecardattack": PicksAnother(); break;
            // "[text not copied]", but the patch of 26 June 2009: "[text not copied]" The beta has the
            // script GateFix that does it, for the first second and the last, and the short Gate during Destiny holds him all along. See Spells.Interrupt.
            // "This takes 3 seconds to cast", but the beta's own Instagate.luaobj holds 4, as every script since, and a film of 11 August 2009 shows a bar of 4 seconds.

            // Fiddlesticks: "[text not copied]". September: 16 magic resistance less.
            case "paranoiamisschance":
                Put("IncPermanentStat", "Delta=-16", "Delta", .1f, Text);
                Put("IncPermanentStat", "Delta=16", "Delta", -.1f, Text);
                Put("IncPermanentStat", "", "Stat", new ScriptName("IncPermanentFlatMissChanceMod"), Text);
                break;
            case "drain":
                Value("ChannelDuration", 8f, Text);
                Put("SpellBuffAdd", "Duration=6", "Duration", 8f, Text);
                Put("ExecutePeriodically", "", "TimeBetweenExecutions", .497f, Text); // 16 times half of the health of a second
                break;
            case "darkwind":
                Put("ApplyDamage", "", "Damage", 115f, Text);
                // 0.9.22.15: "[text not copied]". The text says 1 second for each strike. The first strike counts no mark yet.
                Put("Math", "DestVar=DurationByStack", "Src2Value", 1f, Earlier);
                Put("Math", "DestVar=DarkWindDuration", "Src2Value", 2f, Earlier);
                break;
            // "flock wildly around Fiddlesticks", 0.4 of the ability power each second, in two halves. In the beta the spell has no target place.
            case "crowstorm":
                Put("ApplyDamage", "", "SpellDamageRatio", .2f, File);
                Cut("TeleportToPosition", "", "the jump to the target place", Text);
                Cut("FaceDirection", "", "the turn to the target place", Text);
                break;

            // Kayle, Reckoning: "[text not copied]". The beta has the files
            // of both marks. In September nothing gives the first one any more; that every allied champion has it, near or far, is how the text reads.
            case "charscriptjudicator":
                Before("ForEachUnitInTargetArea", "", "who kills an allied champion is marked for Reckoning", Text, AlliesMarked());
                break;
            case "reckoningmarker": Put("SpellBuffAdd", "BuffName=ReckoningTarget", "Duration", 10f, Text); break;
            case "reckoning": Put("SpellBuffRemove", "BuffName=ReckoningTarget", "AttackerVar", null, "the mark comes from the fallen ally, not from Kayle, as in ReckoningMarker of September; one kill serves once"); break;
            // The text knows nothing of the revenge for a fallen ally.
            case "righteousfury": // "[text not copied]"
                Before("OverrideAutoAttack", "", "the attacks have the level of the spell", Text, Block("GetSlotSpellInfo", ("DestVar", "Level"), ("SpellSlotValue", 3f), ("SpellbookType", Name("SPELLBOOK_CHAMPION")), ("SlotType", Name("SpellSlots")), ("OwnerVar", "Owner"), ("Function", Name("GetSlotSpellLevel"))));
                Put("OverrideAutoAttack", "", "AutoAttackSpellLevelVar", "Level", Text);
                break;
            case "holyfervorauranoparticle": Drop("BuffOnDeath", "the attack speed for a fallen ally", Text); break;

            // Master Yi, Alpha Strike: he is gone while the streak flies, as a film of 5 September 2009 shows. The script waits half a second first, which is the
            // length of the gesture: there the event came with the start of the gesture, here it comes when the spell leaves. So there is nothing left to wait for.
            case "charscriptmasteryi": Put("SetVarInTable", "DestVar=WillTakeEffect", "SrcValue", true, "seen on a film of 2009"); break;
            case "alphastriketeleport":
                Before("SpellBuffRemove", "TargetVar=Unit", "he goes on to attack the champion he struck first", Newer,
                    IsHero("Unit")([Block("IssueOrder", ("WhomToOrderVar", "Owner"), ("TargetOfOrderVar", "Unit"), ("Order", Name("AI_ATTACKTO")))]));
                break;

            // Alistar: "20/30/40/50% additional damage to Turrets". In September every passive of three steps changes at 1/7/13 and those of six at 1/4/7/10/13/16.
            // Those of four steps (Sivir, Twitch, the lizard's blessing) change at 1/6/11/16, all but Rebirth and Soul Siphon.
            case "charscriptminotaur":
                Drop("CharOnNearbyDeath", "the four seconds taken off the cooldown by each death, a condition stands in their place", Text);
                Put("SetVarInTable", "DestVar=BaseBlockAmount", "SrcValueByLevel", Steps(.8f, .7f, .6f, .5f), Text + ", the levels are deduced");
                break;
            case "colossalstrength": Put("SetVarInTable", "DestVar=CurrentDamage", "SrcValueByLevel", Steps(20, 30, 40, 50), Text + ", the levels are deduced"); break;
            // Headbutt is cast in an instant, so the client plays no gesture by itself. The script starts "Spell2" again and again on the one who is hit; in the beta
            // "Spell2" is the gesture that the file of this spell gives to Alistar.
            case "headbutt":
                Cut("PlayAnimation", "", "the gesture on the target", File);
                HitsAsHeArrives();
                break;
            case "triumphantroar": Put("Math", "Src2Value=0.4", "Src2Value", .3f, File); break;

            // Ryze: 10/20/30/40/50 %. September asks for level 2 three times and so gives 50 % at levels 3 and 4.
            case "ryzearcanemasteryattack":
                if (Find("ElseIf", "Value2=2") is [_, var third, var fourth]) { (third.Params["Value2"], fourth.Params["Value2"]) = (3f, 4f); Note("10/20/30/40/50 % of the ability power, September gives 50 % from level 3 on", Text); }
                break;

            // Sion: 16 seconds from the cast, and nothing about a second cast.
            case "deathscaress":
                Cut("SetSlotSpellCooldownTime", "", "the second cast and its own cooldown", Text);
                Cut("SetManaCostInc", "", "the price of the second cast", Text);
                // In September a second spell of Sion makes the shield. The beta's Sion has no second spell.
                if (other("DeathsCaressFull")?.Events.GetValueOrDefault("TargetExecute") is { } makes) { script.Events["TargetExecute"] = makes; Note("the spell makes its shield itself", File); }
                break;

            // "Increase Sion's damage by 25/35/45/55/65". Until 1.0.0.132 a level learned while Enrage is on raised its price at once, and its damage only
            // when it was turned on again.
            case "enrage":
                script.Events["BuffOnLevelUpSpell"] = [If("If",
                    [Block("IncPermanentStat", ("Stat", Name("IncPermanentFlatPhysicalDamageMod")), ("TargetVar", "Owner"), ("Delta", 10f)),
                     Block("Math", ("DestVar", "BonusDamage"), ("DestVarTable", "InstanceVars"), ("MathOp", Name("MO_ADD")), ("Src1Var", "BonusDamage"), ("Src1VarTable", "InstanceVars"), ("Src1Value", 0f), ("Src2Value", 10f))],
                    ("Src1Var", "Slot"), ("Value2", 2f), ("CompareOp", Name("CO_EQUAL")))];
                Note("a level learned while it is on counts at once", Newer);
                break;

            // Sivir
            case "ricochetattack": Put("Math", "DestVar=DamagePercent", "Src2Value", .77f, Text); break;
            case "onthehunt": HalfForAllies(); break;

            // Soraka: "[text not copied]". September: 10, up to 20 times, and its text says so.
            case "starcall":
                Put("SetVarInTable", "DestVar=ResistanceMod", "SrcValue", -8f, Text);
                Put("SpellBuffAdd", "", "MaxStack", 1f, Text);
                Put("SpellBuffAdd", "", "BuffAddType", new ScriptName("BUFF_REPLACE_EXISTING"), Text);
                break;

            // "[text not copied]" September heals once more as the blessing ends, 0.1 s after the last second. The script of
            // 20 October 2009, the same otherwise, does not.
            case "astralblessing": Drop("OnBuffDeactivate", "the heal as the blessing ends", Text + " and the script of 20 October 2009, deduced"); break;

            // Teemo: "8 Sec Cooldown".
            case "movequick": Put("Math", "DestVar=NewCooldown", "Src2Value", 8f, Text); break;

            // Tristana
            // 0.9.22.16: "bonus range 0-162, from 0-180".
            case "charscripttristana": Put("SetVarInTable", "DestVar=BonusRange", "SrcValueByLevel", By([.. Enumerable.Range(0, 18).Select(l => l * 10f)]), Later); break;
            case "drawabead": Put("SetVarInTable", "DestVar=tooltipAmount", "SrcValueByLevel", By([.. Enumerable.Range(0, 18).Select(l => l * 10f)]), Later); break;
            // Explosive Shot is paid for, as its text says. In the beta it probably was not: 0.9.25.24 has "now properly costs mana", and what changed in its file and its script at that
            // time is that it stopped being a toggle (IsToggleSpell 1, SpellToggleSlot 3). A fault of 2009, left out.
            // Noxious Trap keeps the 2 seconds of its script before it hides: 1.0.0.86 (June 2010) has "[text not copied]".
            // Rocket Jump keeps the 300 of its script. The 210 in the beta's file is the value that spells without an area have too: 0.9.22.15 had "removed AoE cursor (still AoE)".

            // Warwick
            case "charscriptwolfman": Put("SetVarInTable", "DestVar=LifeStealAmount", "SrcValueByLevel", Thirds(6, 11, 16), Text); break;
            // Its speed is given again every two seconds, which only renews its time: near the same prey a new level counted for nothing until 1.0.0.132.
            case "bloodscent":
                script.Events["BuffOnLevelUpSpell"] = [If("If",
                    [Block("GetSlotSpellInfo", ("DestVar", "Level"), ("Function", Name("GetSlotSpellLevel")), ("OwnerVar", "Owner"), ("SlotType", Name("SpellSlots")), ("SpellSlotValue", 2f), ("SpellbookType", Name("SPELLBOOK_CHAMPION"))),
                     Block("SetVarInTable", ("DestVar", "MoveSpeedBuff"), ("DestVarTable", "InstanceVars"), ("SrcValueByLevel", By(.2f, .25f, .3f, .35f, .4f)))],
                    ("Src1Var", "Slot"), ("Value2", 2f), ("CompareOp", Name("CO_EQUAL")))];
                Note("a level learned while it is on counts at once", Newer);
                break;
            // Infinite Duress keeps the 2.23 s of its script: the beta's own InfiniteDuress.luaobj, of which only the first values are left, says so. Its text says 2, in September too.

            // Nunu: "for 4 seconds".
            case "absolutezero":
                // It hurts up to 650 and slows up to 525. The file of the beta says 550, and still did in September, when a second value, CastRangeDisplayOverride 650, came to show the
                // right circle. No patch note changes the 650, and 1.0.0.52 raised only the 525.
                Value("ChannelDuration", 4f, Text);
                Put("SpellBuffAdd", "TargetVar=Owner;Duration=3", "Duration", 4f, Text);
                // "[text not copied]": the script keeps the time there, and looked for it elsewhere.
                Put("Math", "DestVar=TotalTime", "Src2VarTable", "CharVars", Text);
                // 0.9.25.24: "Slow increased to 45% from 40%". The 15 % on attacks did not change before November (1.0.0.52).
                Put("SetVarInTable", "DestVar=MovementSpeedMod", "SrcValueByLevel", By(-.4f, -.4f, -.4f), Later);
                break;

            // Ashe
            case "frostarrowapplicator": Put("SetVarInTable", "DestVar=MovementSpeedMod", "SrcValueByLevel", By(-.15f, -.2f, -.25f, -.3f, -.35f), Text); break;
            // "[text not copied]".
            case "enchantedcrystalarrow":
                Put("ApplyDamage", "SpellDamageRatio=0.5", "DamageByLevel", By(300, 500, 700), Text);
                Put("ApplyDamage", "SpellDamageRatio=0.5", "SpellDamageRatio", 1f, Text);
                Put("SpellBuffAdd", "BuffName=Chilled", "DurationByLevel", null, Text);
                Put("SpellBuffAdd", "BuffName=Chilled", "DurationVar", "StunDuration", Text);
                break;

            // Tryndamere: "up to +150%".
            case "charscriptdarkchampion": Put("SetVarInTable", "DestVar=CritChanceMultiplier", "SrcValueByLevel", Thirds(1.5f, 1.5f, 1.5f), Text); break;
            // The Bloodlusts that Undying Rage gives keep 7 % of attack speed: the script of September still has it, older than the 8 % that July gave to the others.
            // "Costs @Effect3Amount@ Health", and Effect3 is 0.
            case "mockingshout":
                Put("SetVarInTable", "DestVar=HealthCost", "SrcValueByLevel", By(0, 0, 0, 0, 0), File);
                Put("SetVarInTable", "DestVar=MoveSpeedMod", "SrcValueByLevel", By(-.3f, -.4f, -.5f, -.6f, -.7f), Text);
                break;
            // Only the text of September says that the spells are free under Undying Rage.
            case "slash": Cut("IfHasBuff", "BuffName=UndyingRage", "the free cast under Undying Rage", Text); break;

            // Jax
            // 0.9.22.16: the bonus damage of Empower cannot be critical any more. That it grew with the critical strike of the attack that carries it is a guess.
            case "empower":
                Before("ApplyDamage", "DamageVar=DamageBonus", "the bonus damage is critical with the attack", Later + ", the way is " + Guess,
                    If("If", [Block("GetStat", ("Stat", Name("GetCritDamage")), ("TargetVar", "Owner"), ("DestVar", "CritDamage")),
                        Block("Math", ("Src1Var", "DamageBonus"), ("Src2Var", "CritDamage"), ("Src1Value", 0f), ("Src2Value", 0f), ("DestVar", "DamageBonus"), ("MathOp", Name("MO_MULTIPLY")))],
                        ("Src1Var", "HitResult"), ("Value2", Name("HIT_Critical")), ("CompareOp", Name("CO_EQUAL"))));
                break;
            case "counterstrike": Put("ApplyDamage", "", "SpellDamageRatio", 1f, File); break;
            case "counterstrikedodgeup":
                Put("Math", "DestVar=LvlDodgeMod", "Src2Value", .025f, Text);
                Put("Math", "DestVar=DodgeMod", "Src2Value", .075f, Text);
                break;
            // "[text not copied]" September: 10.
            case "relentlessassault":
                Put("SetVarInTable", "DestVar=AttackSpeedPerLevel", "SrcValueByLevel", By(.08f, .12f, .16f), Text);
                Put("If", "Src1Var=NumSwings;CompareOp=CO_LESS_THAN_OR_EQUAL", "Value2", 7f, Text);
                break;

            // Morgana. 0.9.22.16: "no longer removes Chronoshift".
            case "blackshield": Before("SpellBuffRemoveType", "Type=BUFF_Stun", "the shield removes Chrono Shift", Later, Block("SpellBuffRemove", ("TargetVar", "Target"), ("AttackerVar", "Nothing"), ("BuffName", "ChronoShift"))); break;
            // 90/150/245/315/440 (+1.2) over the whole time, shared among the hits, one at once and then two a second.
            case "darkbinding":
                Put("SetVarInTable", "DestVar=DamageAmount", "SrcValueByLevel", By(90 / 6f, 150 / 6f, 245 / 7f, 315 / 7f, 440 / 8f), Text);
                Put("SpellBuffAdd", "", "DurationByLevel", By(3, 3.25f, 3.5f, 3.75f, 4), Text);
                Put("ApplyDamage", "", "SpellDamageRatio", .15f, File);
                break;
            case "tormentedsoil": Put("ForEachUnitInTargetArea", "", "Range", 250f, File); break;
            case "soulshackles":
                Put("IncStat", "Delta=-0.2", "Delta", -.3f, Text);
                HoldsToTheEnd();
                break;

            // Singed
            case "empoweredbulwark": Put("Math", "DestVar=HealthMod", "Src2Value", .3f, Text); break;
            case "megaadhesive": Put("SetVarInTable", "DestVar=Duration", "SrcValueByLevel", By(5, 5, 5, 5, 5), Text); break;
            case "megaadhesiveapplicator": Put("ForEachUnitInTargetArea", "", "Range", 250f, File); break;

            // Evelynn: "[text not copied]". September leaves the turrets out.
            case "silentkiller": Fill("ElseIf", "CompareOp=CO_IS_TYPE_TURRET", "DestVar=DamageAmount", "turrets do half damage too", Text); break;

            // Twitch: "1.25 sec delay on Stealth", "550 distance farther".
            case "hideinshadows_internal":
                Put("If", "Src1Var=TimeSinceLastHit", "Value2", 1.25f, Text);
                Put("PushCharacterFade", "fadeTime=1.5", "fadeTime", 1.25f, Text);
                break;
            case "fullautomatic":
                Put("SetVarInTable", "DestVar=AttackSpeedMod", "SrcValueByLevel", By(.4f, .8f, 1.2f), Text);
                Put("IncStat", "Delta=525", "Delta", 550f, Text);
                break;
            // SprayAndPrayAttack keeps its 100 % for all: 0.9.22.15 gave it, and 0.9.25.24 only corrected the text, which still said 70 % after the first target.
            // 0.9.22.16: "[text not copied]".
            case "hideinshadows": Cut("SetManaCostInc", "", "the free way out of hiding", Later); break;

            // The camps multiply their blows by 1.43, as if to undo dr_UnitToHero (0.7) of Constants.var. In a game filmed in October 2009 (Iqatz9bIzRA) with these same scripts,
            // six kinds of monster (Dragon, both elders, golem, young lizard, wolf) do 0.7 of their file to a champion and no more: the factor does nothing there. Why is not known;
            // that it was the same in August is deduced. The wolf has it in a file that the game does not find by its name.
            case "charscriptancientgolem" or "charscriptlizardelder" or "charscriptyounglizard" or "charscriptgolem" or "charscriptgiantwolf" or "charscriptwraith" or "charscriptlesserwraith"
                or "charscriptlizard" or "charscriptdragon":
                Cut("Math", "DestVar=DamageAmount;Src2Value=1.43", "the 1.43 on its blows", "a game filmed in October 2009"); break;

            // Baron Nashor. Two later patches of 2009: 0.9.22.16 gave Wrath of the Ancients its cooldown, and the beta has no WrathCooldown script.
            // 0.9.25.24, "can no longer be outranged": the script takes no damage from beyond 700.
            case "charscriptworm":
                Cut("SpellBuffAdd", "BuffName=WrathCooldown", "the cooldown of Wrath of the Ancients", "patch 0.9.22.16");
                foreach (var list in Lists().ToArray()) list.RemoveAll(b => b.Kind == "Else" && b.Inner.Any(i => Fits(i, "SetVarInTable", "DestVar=DamageAmount")));
                Note("without the immunity beyond 700", "patch 0.9.25.24");
                break;
            // 0.9.22.15 made it 50 all game long, with the regeneration that the text of the beta speaks of; 0.9.22.16 made it grow from 20 to 60.
            case "exaltedwithbaronnashor":
                Put("Math", "MathOp=MO_MIN", "Src2Value", 50f, "patch 0.9.22.15");
                Put("Math", "MathOp=MO_MAX", "Src2Value", 50f, "patch 0.9.22.15");
                break;

            // Karthus. 0.9.25.21: "Death Defied duration 8 seconds, from 10".
            case "deathdefied": Put("SpellBuffAdd", "Duration=8", "Duration", 10f, Later); break;
            // 0.9.22.16: "[text not copied]". Its files show how: the mark, FallenOneTarget, is Nondispellable from that version on and is
            // not in the beta. So Cleanse took the mark away, and the blow must have asked for it: this last step is deduced.
            case "fallenone":
                foreach (var list in Lists().Where(l => l.Any(b => Fits(b, "ApplyDamage", "TargetVar=Unit"))).ToArray())
                {
                    var hurt = list.ToArray();
                    list.Clear();
                    list.Add(If("IfHasBuff", [.. hurt], ("OwnerVar", "Unit"), ("AttackerVar", "Owner"), ("BuffName", "FallenOneTarget")));
                }
                Put("SpellBuffAdd", "BuffName=FallenOneTarget", "Duration", 3.5f, Guess); // the mark lasts until the blow
                Note("hurts only those who still have its mark, which Cleanse removes", Later);
                var marked = Block("ForEachUnitInTargetArea", ("AttackerVar", "Owner"), ("CenterVar", "Owner"), ("Range", 25000f), ("Flags", "AffectEnemies AffectHeroes "), ("IteratorVar", "Unit"));
                marked.Inner.Add(Block("SpellBuffRemove", ("TargetVar", "Unit"), ("AttackerVar", "Attacker"), ("BuffName", "FallenOneTarget")));
                script.Events["ChannelingCancelStop"] = [marked];
                Note("its marks end when it is broken off", Newer);
                break;
            case "defile":
                Value("Nondispellable", false, File); // so Chrono Shift puts it out when it brings Karthus back
                Put("SetVarInTable", "DestVar=ManaCost", "SrcValueByLevel", By(25, 35, 45, 55, 65), File);
                break;
            case "wallofpain": Put("SpellBuffAdd", "Duration=7", "Duration", 9f, Text); break;
            // "[text not copied]"
            case "charscriptlich": ManaOfTheDead(); break;

            // Cho'Gath
            case "charscriptgreenterror":
                Put("SetVarInTable", "DestVar=HealAmount", "SrcValueByLevel", By(30, 32, 35, 37, 40, 42, 45, 47, 50, 52, 55, 57, 60, 62, 65, 67, 70, 72), Text);
                // "[text not copied]". The script looks for a mark on that target which nothing sets.
                Before("SpellCast", "SlotNumber=0", "the target of the attack is spared by the spikes", Text, Block("SpellBuffAdd", ("TargetVar", "Target"), ("AttackerVar", "Owner"), ("BuffName", "VorpalSpikesMissleBuff"),
                    ("BuffAddType", Name("BUFF_RENEW_EXISTING")), ("BuffType", Name("BUFF_Internal")), ("MaxStack", 1f), ("NumberStacks", 1f), ("Duration", .5f), ("BuffVarsTable", "NextBuffVars"), ("TickRate", 0f)));
                break;
            case "vorpalspikesmissle": Put("ApplyDamage", "", "DamageByLevel", By(20, 40, 60, 80, 100), Text); break;
            case "rupture": Put("ForEachUnitInTargetAreaAddBuff", "", "Range", 175f, File); break;
            case "rupturelaunch": Put("SpellBuffAdd", "BuffName=RuptureTarget", "Duration", 4f, Text); break;
            case "feast": Put("Math", "DestVar=HalfAbilityPower", "Src2Value", 0f, File); break;

            // Amumu: 2/2.25/2.5/2.75/3 % each second. The text has a condition in place of the cooldown that hits shorten.
            case "auraofdespair":
                Put("Math", "Src2Value=0.003", "Src2Value", .0025f, Text);
                Put("Math", "Src2Value=0.02", "Src2Value", .0175f, Text);
                break;
            case "tantrum": Drop("BuffOnBeingHit", "the second taken off the cooldown by each hit, a condition stands in its place", Text); break;

            // Rammus: "[text not copied]" September holds them in place for the same half second, and its text no longer says stun.
            case "powerball":
                Put("SetVarInTable", "DestVar=SlowPercent", "SrcValueByLevel", By(-.4f, -.45f, -.5f, -.55f, -.6f), Text);
                Put("SetSlotSpellCooldownTime", "SrcValue=1", "SrcValue", 0f, Later); // 0.9.22.16: "[text not copied]"
                break;
            case "powerballstun": Kind("ApplyRoot", "ApplyStun", Text); break;

            // Anivia: "[text not copied]". September: 20 %.
            case "glacialstorm":
                Put("SetVarInTable", "DestVar=AttackSpeedMod", "SrcValue", -.3f, Text);
                Put("SetVarInTable", "DestVar=MovementSpeedMod", "SrcValue", -.3f, Text);
                // The radius stays at the 400 of the script: the circle that the beta draws has its edge there. The 300 of the file is the one of the cursor.
                Put("SetSlotSpellCooldownTime", "SrcValue=1", "SrcValue", 0f, Later); // 0.9.22.16: "[text not copied]"
                Cut("If", "Src1Var=canCast", "the end of the storm when Anivia is stunned or silenced", Later); // 0.9.25.24
                break;
            // 0.9.25.21: "detonation area 210, from 230".
            // 0.9.25.24: the wait before the second cast "reduced by 2 seconds". September has 0.3, and the wiki's history of Anivia gives 0.2 for the same line.
            case "flashfrost":
                Put("ForEachUnitInTargetArea", "Range=210", "Range", 230f, Later);
                Put("SetSlotSpellCooldownTime", "SrcValue=0.3", "SrcValue", .5f, Later + ", read as 0.2 s with the wiki");
                break;
            // 0.9.25.21: "armor -50/-30/0/30, from -40/-20/0/20/40".
            case "rebirthready":
                Put("SetVarInTable", "DestVar=RebirthArmorMod", "SrcValueByLevel", By([.. Enumerable.Range(1, 18).Select(l => l >= 15 ? 40f : l >= 12 ? 20 : l >= 8 ? 0 : l >= 5 ? -20 : -40)]), Later + ", the levels are " + Guess);
                // September takes the blow from the egg, which is full by then: who had all her health when she fell got an egg with 1 left.
                Put("Math", "DestVar=DamageAmount", "Src2Var", "CurHealth", Newer); Put("Math", "DestVar=DamageAmount", "Src2Value", 0f, Newer);
                break;

            // 0.8.21.110: Rebirth rests only when Anivia was reborn. 0.9.25.24 changed it.
            case "rebirth":
                RestsWhenReborn();
                EggOutlivesTheBlow();
                break;

            // Kassadin: "Upon reaching 4 charges".
            case "forcepulse" or "forcepulsechaos": Put("SpellBuffAdd", "BuffName=ForcePulseCounter", "MaxStack", 4f, Text); break;
            case "forcepulsecounter": Put("If", "Src1Var=Count", "Value2", 4f, Text); break;
            case "riftwalk":
                Put("Math", "DestVar=ExtraCost", "Src1Value", 110f, Text);
                // The price goes back after 8 seconds, as in September: 0.9.22.9 changed it from 7, and the text was not corrected.
                // 180 is the size of the cursor. In September the file has 270, the area of the script, so the two went together: 180 is the area of the beta.
                Put("ForEachUnitInTargetArea", "", "Range", 180f, File);
                break;

            // Gangplank
            case "scurvystrike": Put("SpellBuffAdd", "", "Duration", 7f, Text); break;
            // "[text not copied]". September gives 65 % of it.
            case "parley": Put("Math", "DestVar=BaseDamage", "Src1Value", 1f, Text); break;
            case "removescurvy": Put("Math", "DestVar=AbilityPower", "Src2Value", .3f, File); break;
            // "[text not copied]", "inspiring nearby champions". September: "himself and nearby champions".
            case "raisemorale":
                Put("IncStat", "Stat=IncPercentMovementSpeedMod", "DeltaByLevel", By(.04f, .06f, .08f, .1f, .12f), Text);
                Put("SetVarInTable", "DestVar=MoveSpeedMod", "SrcValueByLevel", By(.04f, .06f, .08f, .1f, .12f), Text);
                Put("ForEachUnitInTargetArea", "", "Flags", "AffectFriends AffectHeroes NotAffectSelf ", Text);
                NotWhileRecharging();
                break;
            case "cannonbarrage":
                Put("SpellBuffAdd", "BuffName=CannonBarrage", "Duration", 8f, Text);
                // The balls keep the 700 of September: 400, the radius in the beta's spell file, is only that of the cursor. The circle that the beta draws
                // on the ground for this spell has its edge near 730.
                // 0.9.25.21: "[text not copied]". These are the four places around which September throws 48 % of the balls.
                Cut("If", "Value1=0.15", "the balls thrown around the first place", Later);
                Cut("ElseIf", "Value1=0.15", "the balls thrown around the three other places", Later);
                foreach (var list in Lists())
                    if (list.FindIndex(b => b.Kind == "Else" && b.Inner.Exists(i => Fits(i, "GetRandomPointInAreaPosition", "Radius=600"))) is >= 0 and var at) { var all = list[at].Inner; list.RemoveAt(at); list.InsertRange(at, all); }
                Put("GetRandomPointInAreaPosition", "Radius=600", "InnerRadius", 0f, Later);
                Put("GetRandomPointInAreaPosition", "Radius=600", "Radius", 700f, File);
                break;
            case "cannonbarrageball":
                Put("SetVarInTable", "DestVar=DamageAmount", "SrcValueByLevel", By(150, 200, 250), Text);
                Put("SetVarInTable", "DestVar=MoveSpeedMod", "SrcValueByLevel", By(-.4f, -.5f, -.6f), Text);
                break;

            // Taric
            case "imbue": Put("Math", "Src2Value=1.4", "Src2Value", 1.25f, Text); break;
            case "shatteraura": Put("SetVarInTable", "DestVar=ArmorBonus", "SrcValueByLevel", By(20, 30, 40, 50, 60), Text); break;
            case "shatter": Put("SetVarInTable", "DestVar=ArmorReduction", "SrcValueByLevel", By(-20, -30, -40, -50, -60), Text); break;
            case "charscriptgemknight":
                Drop("UpdateSelfBuffStats", "the second armor bonus, which also stayed during the cooldown", Text);
                Before("Math", "DestVar=NewCooldown", "each hit takes 2/2.25/2.5/2.75/3 seconds off Imbue", Text, Block("SetVarInTable", ("DestVar", "PerHit"), ("SrcValueByLevel", By(2, 2.25f, 2.5f, 2.75f, 3))));
                Put("Math", "DestVar=NewCooldown", "Src2Var", "PerHit", Text);
                break;
            // "[text not copied]", and the text has no loss of damage with the distance. September: 2 s at most, and less damage from afar.
            case "dazzle":
                Put("SetVarInTable", "DestVar=BaseDamage", "SrcValueByLevel", By(80, 130, 180, 230, 280), Text);
                Put("Math", "MathOp=MO_MIN", "Src2Value", 2.5f, Text);
                // September gets to its longest stun, 2 s, at 640, about the range of 650: 2.5 s are reached there when 130 takes the place of 160.
                Put("If", "Src1Var=Distance", "Value2", 130f, "deduced from September");
                Put("Math", "DestVar=StunMult", "Src2Value", 130f, "deduced from September");
                Cut("Math", "DestVar=DazzleDamage;Src2Var=DamageMult", "the damage lost with the distance", Text);
                Before("Math", "DestVar=DazzleDamage;Src1Var=BaseDamage", "0.8 of the ability power", File, Block("Math", ("Src1Var", "APStat"), ("Src1Value", 0f), ("Src2Value", .8f), ("DestVar", "APStat"), ("MathOp", Name("MO_MULTIPLY"))));
                break;
            case "radiance":
                Put("SetVarInTable", "DestVar=ManaCost", "SrcValueByLevel", By(40, 55, 70), File);
                Put("SetVarInTable", "DestVar=ManaCostInc", "SrcValueByLevel", By(0, 0, 0), File);
                Put("Math", "DestVar=NewCooldown", "Src1Value", 15f, File);
                break;

            // Veigar: "[text not copied]" September: a steal from every champion around him.
            case "charscriptpermission": AttacksWeaken(); break;
            case "entropy": Drop("BuffOnUpdateActions", "the steal from everyone around", Text); break;
            case "entropyaploss":
                Put("Math", "DestVar=AbilityPowerToSteal;MathOp=MO_MULTIPLY", "Src2Value", .25f, Text);
                Cut("Math", "MathOp=MO_MIN", "the limit by level", Text);
                Cut("IncPermanentStat", "TargetVar=Attacker", "the gain for Veigar", Text);
                break;
            case "meteor":
                Put("SpellBuffAdd", "", "Duration", 2f, Text);
                Put("ForEachUnitInTargetArea", "", "Range", 160f, File);
                break;
        }
        return done;

        // Building

        static object By(params float[] levels) => levels.Select(l => (object?)l).ToArray();
        static object Steps(float a, float b, float c, float d) => By([.. Enumerable.Range(1, 18).Select(l => l > 15 ? d : l > 10 ? c : l > 5 ? b : a)]);
        static object Thirds(float a, float b, float c) => By([.. Enumerable.Range(1, 18).Select(l => l > 12 ? c : l > 6 ? b : a)]);
        static ScriptName Name(string text) => new(text);
        static Block AlliesMarked()
        {
            var each = Block("ForEachUnitInTargetArea", ("AttackerVar", "Owner"), ("CenterVar", "Owner"), ("Range", 25000f), ("Flags", "AffectFriends AffectHeroes NotAffectSelf "), ("IteratorVar", "Unit"));
            each.Inner.Add(Block("SpellBuffAdd", ("TargetVar", "Unit"), ("AttackerVar", "Owner"), ("BuffName", "ReckoningMarker"), ("BuffAddType", Name("BUFF_RENEW_EXISTING")), ("BuffType", Name("BUFF_Internal")),
                ("MaxStack", 1f), ("NumberStacks", 1f), ("Duration", 2f), ("BuffVarsTable", "NextBuffVars"), ("TickRate", 0f)));
            return each;
        }
        static Block Block(string kind, params (string Key, object? Value)[] values) => new(kind, values.ToDictionary(v => v.Key, v => v.Value), []);
        static Block If(string kind, List<Block> inner, params (string Key, object? Value)[] values) => new(kind, values.ToDictionary(v => v.Key, v => v.Value), inner);
        static Func<List<Block>, Block> IsHero(string who) => inner => If("If", inner, ("Src1Var", who), ("CompareOp", Name("CO_IS_TYPE_HERO")));

        // Finding

        void Note(string what, string source) => done.Add($"{script.Name}: {what} (from {source})");
        void Missing(string what) => done.Add($"NOT FOUND in {script.Name}: {what}");

        List<List<Block>> Lists()
        {
            var all = new List<List<Block>>();
            var open = new Stack<List<Block>>(script.Events.Values);
            while (open.TryPop(out var list)) { all.Add(list); foreach (var block in list) open.Push(block.Inner); }
            return all;
        }

        // "Key=Value;Key=Value", all of them.
        static bool Fits(Block block, string kind, string where) =>
            block.Kind == kind && where.Split(';', StringSplitOptions.RemoveEmptyEntries).All(w => w.Split('=') is [var key, var value] && SpellLibrary.Show(block.Params.GetValueOrDefault(key)) == value);

        List<Block> Find(string kind, string where)
        {
            var found = Lists().SelectMany(l => l).Where(b => Fits(b, kind, where)).ToList();
            if (found.Count == 0) Missing($"{kind} {where}");
            return found;
        }

        // Changing

        void Rest(float seconds) => Put("Math", "DestVar=BaseCooldown;Src2Var=CooldownMultiplier", "Src1Value", seconds, File);

        void Put(string kind, string where, string param, object? after, string source)
        {
            foreach (var block in Find(kind, where))
            {
                if (param == "SrcValueByLevel" && block.Params.ContainsKey("SrcVar")) continue; // hands on the same value
                var (old, now) = (SpellLibrary.Show(block.Params.GetValueOrDefault(param)), SpellLibrary.Show(after));
                if (after is null) block.Params.Remove(param); else block.Params[param] = after;
                if (old != now) Note($"{(where.Length > 0 ? where : kind)} {param}: {old} in September 2009, {now} in the beta", source);
            }
        }

        void Value(string name, object after, string source)
        {
            Note($"{name}: {SpellLibrary.Show(script.Values.GetValueOrDefault(name))} in September 2009, {SpellLibrary.Show(after)} in the beta", source);
            script.Values[name] = after;
        }

        void Cut(string kind, string where, string what, string source)
        {
            if (Lists().Sum(l => l.RemoveAll(b => Fits(b, kind, where))) > 0) Note("without " + what, source); else Missing(what);
        }

        void Drop(string name, string what, string source)
        {
            if (script.Events.Remove(name)) Note("without " + what, source); else Missing(name);
        }

        void Wrap(string kind, string where, Func<List<Block>, Block> test, string what, string source)
        {
            foreach (var block in Find(kind, where)) { var outer = test([.. block.Inner]); block.Inner.Clear(); block.Inner.Add(outer); }
            Note(what, source);
        }

        // Copies the block that sets the named variable in the branch after this one into this empty one.
        void Fill(string kind, string where, string model, string what, string source)
        {
            var copy = Find("Math", model).First();
            foreach (var block in Find(kind, where)) block.Inner.Add(copy);
            Note(what, source);
        }

        void Before(string kind, string where, string what, string source, params Block[] more)
        {
            Find(kind, where);
            foreach (var list in Lists())
                for (var i = list.Count - 1; i >= 0; i--)
                    if (Fits(list[i], kind, where)) list.InsertRange(i, more);
            Note(what, source);
        }

        void Kind(string before, string after, string source)
        {
            Find(before, "");
            foreach (var list in Lists())
                for (var i = 0; i < list.Count; i++)
                    if (list[i].Kind == before) list[i] = list[i] with { Kind = after };
            Note($"{after} in place of {before}", source);
        }

        // Longer changes

        // September looks for the one who is charged within 175 while Alistar is on his way, and he goes where that one stood: who walks on is missed. The script of
        // 1.0.0.132 strikes as he arrives, up to 400 away, and makes the gesture as long as the way.
        void HitsAsHeArrives()
        {
            if (Find("ApplyDamage", "") is not [var hurt] || Find("SpellBuffAdd", "BuffName=HeadbuttTarget") is not [var stun] || Find("SpellBuffAdd", "BuffName=nothing;TargetVar=Target") is not [var charge]) return;
            script.Events.Remove("BuffOnUpdateActions");
            (hurt.Params["AttackerVar"], hurt.Params["TargetVar"]) = ("Owner", "Attacker");
            (stun.Params["AttackerVar"], stun.Params["TargetVar"]) = ("Owner", "Attacker");
            (charge.Params["AttackerVar"], charge.Params["TargetVar"], charge.Params["Duration"], charge.Params["BuffType"]) = ("Target", "Attacker", 2f, Name("BUFF_Internal"));
            script.Events["BuffOnMoveSuccess"] =
            [
                Block("DistanceBetweenObjects", ("ObjectVar1", "Owner"), ("ObjectVar2", "Attacker"), ("DestVar", "Distance")),
                If("If", [Block("BreakSpellShields", ("TargetVar", "Attacker")), hurt, stun], ("Src1Var", "Distance"), ("Value2", 400f), ("CompareOp", Name("CO_LESS_THAN_OR_EQUAL"))),
            ];
            script.Events["BuffOnMoveEnd"] = [Block("SpellBuffRemoveCurrent", ("TargetVar", "Owner"))];
            Before("Move", "", "Alistar charges with the gesture of the spell, as long as the way, and strikes as he arrives", Newer,
                Block("DistanceBetweenObjects", ("ObjectVar1", "Attacker"), ("ObjectVar2", "Target"), ("DestVar", "Distance")),
                Block("Math", ("Src1Var", "Distance"), ("Src1Value", 0f), ("Src2Value", 650f), ("DestVar", "Factor"), ("MathOp", Name("MO_DIVIDE"))),
                Block("Math", ("Src1Var", "Factor"), ("Src1Value", 0f), ("Src2Value", .25f), ("DestVar", "Factor"), ("MathOp", Name("MO_MAX"))),
                Block("Math", ("Src1Var", "Factor"), ("Src1Value", 0f), ("Src2Value", .9f), ("DestVar", "Factor"), ("MathOp", Name("MO_MIN"))),
                Block("PlayAnimation", ("AnimationName", "Spell2"), ("ScaleTimeVar", "Factor"), ("TargetVar", "Attacker")));
        }

        // "[text not copied]". September also hurts and stuns when the shackles are taken off early, by Cleanse for one.
        void HoldsToTheEnd()
        {
            if (!script.Events.TryGetValue("OnBuffDeactivate", out var end) || end.Find(b => Fits(b, "If", "Src1Var=Broken")) is not { } holds) { Missing("the end of the shackles"); return; }
            List<Block> strikes = [.. holds.Inner];
            holds.Inner.Clear();
            holds.Inner.Add(If("If", strikes, ("Src1Var", "LifeTime"), ("Value2", 3.9f), ("CompareOp", Name("CO_GREATER_THAN_OR_EQUAL"))));
            Note("they strike a second time only when they held to the end", Text + " and " + Newer);
        }

        // Two blows in the same moment: the second would break the egg that the first one made.
        void EggOutlivesTheBlow()
        {
            if (!script.Events.TryGetValue("OnBuffActivate", out var begin) || !script.Events.TryGetValue("BuffOnUpdateStats", out var update)) { Missing("the egg"); return; }
            begin.Insert(0, Block("SetVarInTable", ("DestVar", "OneFrame"), ("DestVarTable", "InstanceVars"), ("SrcValue", true)));
            update.Add(Block("SetVarInTable", ("DestVar", "OneFrame"), ("DestVarTable", "InstanceVars"), ("SrcValue", false)));
            script.Events["BuffOnPreDamage"] = [If("If", [Block("SetVarInTable", ("DestVar", "DamageAmount"), ("SrcValue", 0f))],
                ("Src1Var", "OneFrame"), ("Src1VarTable", "InstanceVars"), ("Value2", true), ("CompareOp", Name("CO_EQUAL")))];
            Note("nothing hurts the egg in the moment it is made", Newer);
            // September takes the picture of the running time away only when the egg was broken.
            if (script.Events.GetValueOrDefault("OnBuffDeactivate")?.Find(b => Fits(b, "If", "Src1Var=Owner;CompareOp=CO_IS_DEAD")) is not { } broken) { Missing("the end of the egg"); return; }
            script.Events["OnBuffDeactivate"].InsertRange(0, broken.Inner);
            broken.Inner.Clear();
            Note("the picture of the running time ends with the egg", Newer);
        }

        // "[text not copied]" So the beta has no second cast. The script
        // of September has one, which stops the cards on the one that is shown, and an attack before it is a plain one. That is kept here on purpose, against
        // the text of the beta: it was asked for after a real game, where players press the key again and expect it.
        // The course of the spell is the one of 1.0.0.132, asked for as well: each card stays as long as the others, the first is drawn by lot, the picked card
        // goes with the next attack whatever its colour, and then the cards are gone. The numbers stay those of the beta. The film of 24 November 2009 still
        // shows the old rhythm: 1.5 s of blue, 0.7 s of red and 0.25 s of gold.
        void PickTheCard()
        {
            // The script counts, once each time the buff is updated: 0 and 1 are blue, 2 and 3 red, 4 and 5 gold. In September blue had six of ten, red three and
            // gold one. How often a buff is updated is not in the files: a quarter of a second was measured on a game film of 24 November 2009.
            Put("SpellBuffAdd", "BuffAddType=BUFF_REPLACE_EXISTING", "TickRate", .25f, Film);
            void Count(string on, float before, float now)
            {
                var open = new Stack<Block>(script.Events[on]);
                var found = 0;
                while (open.TryPop(out var block))
                {
                    if (block.Params.GetValueOrDefault("Src1Var") as string == "Counter" && block.Params.GetValueOrDefault("Value2") is float value && value == before && block.Params.TryAdd("Counted", true)) { block.Params["Value2"] = now; found++; }
                    foreach (var inner in block.Inner) open.Push(inner);
                }
                if (found == 0) Missing($"{on} Counter {before}");
            }
            Count("OnBuffActivate", 5, 2); Count("OnBuffActivate", 9, 4);
            Count("BuffOnUpdateActions", 6, 2); Count("BuffOnUpdateActions", 9, 4); Count("BuffOnUpdateActions", 10, 6);
            Count("BuffOnSpellCast", 6, 2); Count("BuffOnSpellCast", 5, 1); Count("BuffOnSpellCast", 8, 3); Count("BuffOnSpellCast", 9, 4);
            foreach (var (chance, now, card) in new[] { (.1f, .34f, 0f), (.2f, .67f, 2f), (.3f, 2f, 4f) })
                foreach (var block in Lists().SelectMany(l => l).Where(b => b.Params.GetValueOrDefault("Src1Var") as string == "Rnd1" && b.Params.GetValueOrDefault("Value2") is float value && MathF.Abs(value - chance) < .001f && b.Params.TryAdd("Counted", true)).ToArray())
                {
                    block.Params["Value2"] = now;
                    foreach (var start in block.Inner.Where(b => Fits(b, "SetVarInTable", "DestVar=Counter"))) start.Params["SrcValue"] = card;
                }
            // Blue is a card like the others: once picked it is thrown, and that ends the spell. The attack that it takes the place of starts anew (CancelAttack, February 2010).
            Put("SetVarInTable", "DestVar=Frozen;SrcValue=2", "SrcValue", 1f, Newer);
            foreach (var block in script.Events["BuffOnSpellCast"].SelectMany(All).Where(b => b.Kind == "OverrideAutoAttack")) block.Params["CancelAttack"] = true;
            script.Events["BuffOnPreAttack"] =
            [
                InVars("If", "Frozen", "CO_EQUAL", 0, Block("RemoveOverrideAutoAttack", ("OwnerVar", "Owner"))),
                InVars("If", "Frozen", "CO_EQUAL", 1,
                    InVars("If", "Counter", "CO_LESS_THAN_OR_EQUAL", 1, Card(0)), InVars("ElseIf", "Counter", "CO_LESS_THAN_OR_EQUAL", 3, Card(2)), InVars("Else", "Counter", "CO_GREATER_THAN", 3, Card(3))),
            ];
            // The cards of the beta fade by themselves, for nothing there keeps one longer. A picked card is drawn anew before that.
            var draw = script.Events["OnBuffActivate"].SkipWhile(b => b.Kind != "If").TakeWhile(b => b.Kind is "If" or "ElseIf" or "Else").ToList();
            static IEnumerable<Block> All(Block block) => block.Inner.SelectMany(All).Prepend(block);
            static Block Card(float slot) => Block("OverrideAutoAttack", ("SpellSlot", slot), ("SlotType", Name("ExtraSlots")), ("OwnerVar", "Owner"), ("AutoAttackSpellLevel", 1f));
            static Block InVars(string kind, string name, string test, float value, params Block[] inner) => If(kind, [.. inner], ("Src1Var", name), ("Src1VarTable", "InstanceVars"), ("Value2", value), ("CompareOp", Name(test)));
            Block Set(string name, float value) => Block("SetVarInTable", ("DestVar", name), ("DestVarTable", "InstanceVars"), ("SrcValue", value));
            var add = Block("Math", ("Src1Var", "Drawn"), ("Src1VarTable", "InstanceVars"), ("Src1Value", 0f), ("Src2Value", 1f), ("DestVar", "Drawn"), ("DestVarTable", "InstanceVars"), ("MathOp", Name("MO_ADD")));
            // The one before stays a moment longer, or his head would be bare in between.
            var clear = Block("SpellEffectRemove", ("EffectIDVar", "FormerID"), ("EffectIDVarTable", "InstanceVars"));
            script.Events["OnBuffActivate"].Add(Set("Drawn", 0));
            script.Events["OnBuffDeactivate"].Add(clear);
            script.Events["BuffOnUpdateActions"].AddRange([clear, Set("FormerID", 0),
                InVars("If", "Frozen", "CO_EQUAL", 0, Set("Drawn", 0)),
                InVars("Else", "Frozen", "CO_NOT_EQUAL", 0, add,
                    InVars("If", "Drawn", "CO_GREATER_THAN_OR_EQUAL", 3, [Set("Drawn", 0), Block("SetVarInTable", ("DestVar", "FormerID"), ("DestVarTable", "InstanceVars"), ("SrcVar", "EffectID"), ("SrcVarTable", "InstanceVars")), .. draw])),
            ]);
            script.Events["BuffOnSpellCast"].Insert(0, Block("TakeCardAsSeen"));
            script.Events["BuffOnSpellCast"][0].Inner.AddRange([Block("SpellEffectRemove", ("EffectIDVar", "EffectID"), ("EffectIDVarTable", "InstanceVars")), .. draw]);
            Note("a second cast picks the card, as in September and unlike the text of the beta", "a choice made after a real game");
            Note("three cards of half a second each, the first by lot; the picked one is thrown, blue too", Newer);
        }

        // "[text not copied]": the spell is over, and ready again at once.
        void PicksAnother()
        {
            script.Events["TargetExecute"].Add(If("IfHasBuff", [Block("SpellBuffRemove", ("TargetVar", "Owner"), ("AttackerVar", "Owner"), ("BuffName", "PickACard")),
                Block("SetSlotSpellCooldownTime", ("SrcValue", 0f), ("SpellbookType", Name("SPELLBOOK_CHAMPION")), ("SlotType", Name("SpellSlots")), ("SpellSlotValue", 1f), ("OwnerVar", "Owner"))],
                ("OwnerVar", "Owner"), ("AttackerVar", "Owner"), ("BuffName", "PickACard")));
            Note("ends Pick a Card, which is ready again", Text);
        }

        void RestsWhenReborn()
        {
            var end = script.Events["OnBuffDeactivate"];
            var rest = end.FindIndex(b => Fits(b, "SpellBuffAdd", "BuffName=RebirthCooldown"));
            if (rest < 0) { Missing("RebirthCooldown"); return; }
            var ready = new Block("SpellBuffAdd", new(end[rest].Params) { ["BuffName"] = "RebirthReady", ["BuffType"] = Name("BUFF_Aura"), ["Duration"] = 25000f }, []);
            end[rest] = If("If", [end[rest]], ("Src1Var", "Owner"), ("CompareOp", Name("CO_IS_NOT_DEAD")));
            end.Add(If("If", [ready], ("Src1Var", "Owner"), ("CompareOp", Name("CO_IS_DEAD"))));
            Note("no cooldown when Anivia dies as an egg", Earlier);
        }

        // "[text not copied]"
        void HalfForAllies()
        {
            Before("SpellBuffAdd", "BuffName=OnTheHuntAuraBuff", "half for allies", Text,
                Block("SetVarInTable", ("DestVar", "AttackSpeedMod"), ("DestVarTable", "NextBuffVars"), ("SrcValueByLevel", By(.125f, .25f, .375f))),
                Block("SetVarInTable", ("DestVar", "MoveSpeedMod"), ("DestVarTable", "NextBuffVars"), ("SrcValueByLevel", By(.175f, .175f, .175f))));
            Put("SpellBuffAdd", "BuffName=OnTheHuntAuraBuff", "DurationByLevel", By(15, 15, 15), Text);
        }

        void ManaOfTheDead()
        {
            Put("SetVarInTable", "DestVar=ManaToInc", "SrcValueByLevel", By(15, 25, 35, 45, 55), Text);
            foreach (var list in Lists())
                if (list.FindIndex(b => Fits(b, "SetVarInTable", "DestVar=ManaToInc")) is >= 0 and var at)
                    list.Insert(at + 1, IsHero("Target")([Block("SetVarInTable", ("DestVar", "ManaToInc"), ("SrcValueByLevel", By(60, 100, 140, 180, 220)))]));
            Note("60/100/140/180/220 mana for a champion", Text);
        }

        void NotWhileRecharging()
        {
            if (!script.Events.TryGetValue("BuffOnUpdateStats", out var blocks)) { Missing("BuffOnUpdateStats"); return; }
            var read = Block("GetSlotSpellInfo", ("DestVar", "Recharge"), ("SpellSlotValue", 2f), ("SpellbookType", Name("SPELLBOOK_CHAMPION")), ("SlotType", Name("SpellSlots")), ("OwnerVar", "Owner"), ("Function", Name("GetSlotSpellCooldownTime")));
            script.Events["BuffOnUpdateStats"] = [read, If("If", blocks, ("Src1Var", "Recharge"), ("Value2", 0f), ("CompareOp", Name("CO_LESS_THAN_OR_EQUAL")))];
            Note("no passive while the spell recharges", Text);
        }

        void AttacksWeaken()
        {
            var mark = Block("SpellBuffAdd", ("TargetVar", "Target"), ("AttackerVar", "Owner"), ("BuffName", "EntropyAPLoss"), ("BuffAddType", Name("BUFF_RENEW_EXISTING")), ("BuffType", Name("BUFF_CombatDehancer")),
                ("MaxStack", 1f), ("NumberStacks", 1f), ("Duration", 8f), ("BuffVarsTable", "NextBuffVars"), ("TickRate", 0f));
            Block NotA(string result, List<Block> inner) => If("If", inner, ("Src1Var", "HitResult"), ("Value2", Name(result)), ("CompareOp", Name("CO_NOT_EQUAL")));
            script.Events["CharOnHitUnit"] = [NotA("HIT_Dodge", [NotA("HIT_Miss", [IsHero("Target")([mark])])])];
            Note("his attacks take 25 % of a champion's ability power for 8 seconds", Text);
        }
    }
}
