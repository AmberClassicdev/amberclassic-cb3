using System.Numerics;

namespace Amberline.Beta2009;

internal enum Team { Order = 100, Chaos = 200, Neutral = 300 }
internal enum Lane { Right = 0, Center = 1, Left = 2 }

/// <summary>Kinds of lane minion, in the order the barracks object of the client numbers them.</summary>
internal enum MinionKind { Melee = 0, Archer = 1, Caster = 2, Super = 3 }

/// <summary>
/// What the level scripts of the 2009 map say (LEVELS/Map1/Scripts/LevelScript and CreateLevelProps): turrets, waves and their growth.
/// </summary>
internal static class SummonersRift
{
    /// <summary>The two sides that players are on. Monsters belong to neither.</summary>
    public static readonly Team[] PlayerTeams = [Team.Order, Team.Chaos];

    /// <param name="Position">1 inhibitor turret, 2 inner, 3 outer, 4 and 5 beside the nexus, 0 the fountain.</param>
    public sealed record Turret(string Name, string Character, Team Team, int Position, Lane Lane);

    public static readonly Turret[] Turrets =
    [
        new("Turret_T1_R_02", "OrderTurretNormal2", Team.Order, 2, Lane.Right),
        new("Turret_T1_R_03", "OrderTurretNormal", Team.Order, 3, Lane.Right),
        new("Turret_T2_R_01", "ChaosTurretGiant", Team.Chaos, 1, Lane.Right),
        new("Turret_T2_R_02", "ChaosTurretWorm2", Team.Chaos, 2, Lane.Right),
        new("Turret_T2_R_03", "ChaosTurretWorm", Team.Chaos, 3, Lane.Right),
        new("Turret_T1_C_07", "OrderTurretDragon", Team.Order, 1, Lane.Right),
        new("Turret_T1_C_01", "OrderTurretAngel", Team.Order, 5, Lane.Center),
        new("Turret_T1_C_02", "OrderTurretAngel", Team.Order, 4, Lane.Center),
        new("Turret_T1_C_03", "OrderTurretDragon", Team.Order, 1, Lane.Center),
        new("Turret_T1_C_04", "OrderTurretNormal2", Team.Order, 2, Lane.Center),
        new("Turret_T1_C_05", "OrderTurretNormal", Team.Order, 3, Lane.Center),
        new("Turret_T2_C_01", "ChaosTurretNormal", Team.Chaos, 5, Lane.Center),
        new("Turret_T2_C_02", "ChaosTurretNormal", Team.Chaos, 4, Lane.Center),
        new("Turret_T2_C_03", "ChaosTurretGiant", Team.Chaos, 1, Lane.Center),
        new("Turret_T2_C_04", "ChaosTurretWorm2", Team.Chaos, 2, Lane.Center),
        new("Turret_T2_C_05", "ChaosTurretWorm", Team.Chaos, 3, Lane.Center),
        new("Turret_OrderTurretShrine", "OrderTurretShrine", Team.Order, 0, Lane.Center),
        new("Turret_ChaosTurretShrine", "ChaosTurretShrine", Team.Chaos, 0, Lane.Center),
        new("Turret_T1_L_02", "OrderTurretNormal2", Team.Order, 2, Lane.Left),
        new("Turret_T1_L_03", "OrderTurretNormal", Team.Order, 3, Lane.Left),
        new("Turret_T2_L_01", "ChaosTurretGiant", Team.Chaos, 1, Lane.Left),
        new("Turret_T2_L_02", "ChaosTurretWorm2", Team.Chaos, 2, Lane.Left),
        new("Turret_T2_L_03", "ChaosTurretWorm", Team.Chaos, 3, Lane.Left),
        new("Turret_T1_C_06", "OrderTurretDragon", Team.Order, 1, Lane.Left),
    ];

    public const float FirstWave = 90, WaveInterval = 30, SpawnDelay = .8f, UpgradeInterval = 180, TurretsOpenAfter = 10,
        MinionExperienceRadius = 1250, // EXP_GIVEN_RADIUS of the level script
        ExperienceRadius = 1600, // ai_ExpRadius2 of Constants.var
        SuperMinionHaste = .3f, SuperMinionHasteRadius = 800, // patch notes: added in 0.8.21.110, taken out in 0.9.22.16, so the beta has it
        InhibitorDownTime = 300, InhibitorDownTimeMore = 90;
    public const int MeleePerWave = 3, ArchersPerWave = 3, CasterEveryWaves = 3, MaxMinions = 180;

    /// <summary>Radius of the places a building closes: obj_AI_Turret has 125 in the client, the others have theirs in ObjectCFG.cfg.</summary>
    public const float TurretPlace = 125;
    public static float PlaceOf(UnitKind kind, Team team) => kind == UnitKind.Nexus ? team == Team.Order ? 352.8f : 240.8f : team == Team.Order ? 187 : 213.75f;

    /// <summary>What a minion gives when killed, what it gains every three minutes, and for each enemy inhibitor that is down.</summary>
    public sealed record MinionValues(float Experience, float Gold, int HealthUpgrade, int DamageUpgrade, float GoldUpgrade, float MaxGoldBonus, float ExperienceUpgrade,
        int InhibitorHealth, int InhibitorDamage);

    public static MinionValues ValuesOf(MinionKind kind) => kind switch
    {
        MinionKind.Melee => new(64, 18, 20, 1, .5f, 10, 4, 100, 10),
        MinionKind.Archer => new(32, 14, 15, 2, .5f, 10, 2, 60, 18),
        MinionKind.Caster => new(100, 25, 27, 3, 1, 20, 6, 200, 25),
        _ => new(100, 25, 200, 10, 0, 20, 0, 0, 0),
    };

    public static string CharacterOf(Team team, MinionKind kind) => (team == Team.Order ? "Blue_Minion_" : "Red_Minion_") + kind switch
    {
        MinionKind.Melee => "Basic", MinionKind.Archer => "Wizard", MinionKind.Caster => "MechCannon", _ => "MechMelee",
    };

    private static char Letter(Lane lane) => lane switch { Lane.Right => 'R', Lane.Center => 'C', _ => 'L' };

    public static string BarracksOf(Team team, Lane lane) => $"__P_{team}_Spawn_Barracks__{Letter(lane)}01";

    private static int Number(Team team) => (int)team / 100;
    public static string InhibitorOf(Team team, Lane lane) => $"Barracks_T{Number(team)}_{Letter(lane)}1";
    public static string NexusOf(Team team) => $"HQ_T{Number(team)}";

    /// <summary>Points a lane passes through, from the Order side to the Chaos side.</summary>
    public static Vector2[] LanePoints(ClientData data, Lane lane) =>
        Enumerable.Range(2, lane == Lane.Center ? 15 : 16).Select(i => data.SceneObject(1, $"__NAV_{Letter(lane)}0{i}")).ToArray();
}
