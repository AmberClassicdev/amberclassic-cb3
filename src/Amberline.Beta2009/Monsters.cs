using System.Numerics;

namespace Amberline.Beta2009;

/// <param name="Places">Where each monster of a group stands, in the order of the group. Height included, as x, y, z.</param>
/// <param name="Groups">The groups this camp chooses from, each with the same chance.</param>
/// <param name="Respawn">Seconds from the death of the last monster to the next group.</param>
/// <param name="FirstSpawn">Seconds after <see cref="Monsters.Start"/> when the camp first appears.</param>
internal sealed record MonsterCamp(int Number, Vector3[] Places, string[][] Groups, float Respawn, float FirstSpawn = 0)
{
    public Vector3 Center => Places.Aggregate(Vector3.Zero, (sum, place) => sum + place) / Places.Length;
}

/// <summary>The states of Leashed.lua: Idle is INACTIVE, the others are HOSTILE with AI_ATTACK, AI_RETREAT, AI_TAUNTED and AI_FEARED.</summary>
internal enum MonsterMood { Idle, Fighting, GoingHome, Taunted, Afraid }

/// <summary>What a monster remembers besides the values that every unit has.</summary>
internal sealed class MonsterMind(MonsterCamp camp, string name, Vector2 home, float height, int healthBonus)
{
    public MonsterCamp Camp { get; } = camp;
    /// <summary>The name the 2009 script gives it: character, camp, group and place.</summary>
    public string Name { get; } = name;
    public Vector2 Home { get; } = home;
    public float Height { get; } = height;
    /// <summary>What the camp gained by the times it came back. The client adds it to the health in the character file.</summary>
    public int HealthBonus { get; } = healthBonus;
    public MonsterMood Mood { get; set; }
    public float NextLeashCheck { get; set; }
    /// <summary>Where it stood when the fear began, and when it picks its next place to run to.</summary>
    public Vector2 FearPlace { get; set; }
    public float NextWander { get; set; }
    public bool WasAfraid { get; set; }
    public Unit? Taunter { get; set; }
}

/// <summary>
/// The jungle. Camps, times and experience: LEVELS/Map1/Scripts/NeutralMinionSpawn of the beta. Behaviour: DATA/Scripts/Leashed of the beta.
/// Health, damage, armor, gold: the monsters' own files in the beta. What each monster does besides that is in Spells.Monsters.cs.
/// </summary>
internal sealed class Monsters
{
    private const float LeashRadius = 700, LeashPeriod = .5f, HomeReached = 100, FearWander = 500, FearPeriod = 1;
    /// <summary>What the camp gains each time it comes back.</summary>
    private const int HealthPerRespawn = 50;

    private const string Baron = "Worm", Dragon = "Dragon", BlueElder = "AncientGolem", RedElder = "LizardElder";

    private static readonly string[] Dragons = [Dragon], Golems = ["Golem", "Golem"], Wraiths = ["Wraith", "LesserWraith", "LesserWraith", "LesserWraith"],
        Lizards = [RedElder, "YoungLizard", "YoungLizard"], Wolves = ["wolf", "wolf", "GiantWolf"], AncientGolems = [BlueElder, "YoungLizard", "YoungLizard"], Barons = [Baron];

    public static readonly MonsterCamp[] Camps =
    [
        new(1, [new(3652.7f, 42.27f, 7739.37f), new(3452.7f, 42.27f, 7590.37f), new(3852.7f, 42.27f, 7390.37f)], [AncientGolems], 300),
        new(2, [new(3323.68f, 44.8f, 6373.35f), new(3523.68f, 44.8f, 6223.35f), new(3373.68f, 44.8f, 6223.35f), new(3523.68f, 44.8f, 6373.35f)], [Golems, Wolves], 100),
        new(3, [new(6452.91f, 50.28f, 5336.89f), new(6652.91f, 50.28f, 5336.89f), new(6452.91f, 50.28f, 5136.89f), new(6652.91f, 50.28f, 5136.89f)], [Wraiths], 100),
        new(4, [new(7122.62f, 50.38f, 3874.2f), new(7522.62f, 50.38f, 3774.2f), new(7422.62f, 50.38f, 3974.2f)], [Lizards], 300),
        new(5, [new(7916.84f, 50.65f, 2533.96f), new(8216.84f, 50.65f, 2533.96f), new(8066.84f, 50.65f, 2483.96f)], [Wolves, Golems], 100),
        new(6, [new(9354.93f, -77.43f, 4041.92f), new(9354.93f, -77.43f, 4241.92f), new(9554.93f, -77.43f, 4041.92f)], [Dragons], 300),
        new(7, [new(10326.61f, 47.39f, 6801.11f), new(10526.61f, 47.39f, 6801.11f), new(10526.61f, 47.39f, 6601.11f)], [AncientGolems], 300),
        new(8, [new(10451.52f, 51.24f, 8116.42f), new(10651.52f, 51.24f, 7916.42f), new(10651.52f, 51.24f, 8116.42f), new(10601.52f, 51.24f, 8216.42f)], [Wolves, Golems], 100),
        new(9, [new(7397.37f, 48.8f, 9141.41f), new(7597.37f, 48.8f, 9141.41f), new(7597.37f, 48.8f, 9341.41f), new(7397.37f, 48.8f, 9341.41f)], [Wraiths], 100),
        new(10, [new(6504.24f, 51.27f, 10584.56f), new(6704.24f, 51.27f, 10584.56f), new(6504.24f, 51.27f, 10784.56f)], [Lizards], 300),
        new(11, [new(5763.46f, 47.61f, 11844.47f), new(6163.46f, 47.61f, 11844.47f), new(5963.46f, 47.61f, 11944.47f)], [Golems, Wolves], 100),
        new(12, [new(4850.5f, 24.39f, 10525.46f)], [Barons], 420, 380),
    ];

    /// <summary>HERO_EXP_RADIUS of the script, around the place of the death.</summary>
    public const float ExperienceRadius = 1250;

    /// <summary>ExpGiven of the script. The killer and the champions of the killer's team who are near share it.</summary>
    private static float ExperienceOf(string character) => character switch
    {
        "Lizard" => 90, Dragon => 400, "Golem" => 140, BlueElder => 220, "LesserWraith" => 20, RedElder => 200, "GiantWolf" => 90, "YoungLizard" => 30,
        Baron => 800, "wolf" => 50, "Wraith" => 120, _ => 0,
    };

    private readonly World _world;
    private readonly ClientData _data;
    /// <summary>
    /// The script counts its delays from here. The call is in the server; four pairs of a script and a patch note give 100 s each time:
    /// Baron Nashor 380 and "8 minutes" (0.8.22.115), 800 and "15 minutes" (1.0.0.63), the dragon 50 and "2:30" (1.0.0.70), the elders 15 and "1:55" (1.0.0.70).
    /// </summary>
    public const float Start = 100;
    private readonly HashSet<MonsterCamp> _appeared = [];
    private readonly int[] _healthBonus = new int[Camps.Length + 1];

    public Monsters(World world, ClientData data)
    {
        (_world, _data) = (world, data);
        foreach (var camp in Camps)
            _world.Later(Start + camp.FirstSpawn, () => Appear(camp));
    }

    // Camps

    private void Appear(MonsterCamp camp)
    {
        if (!_appeared.Add(camp)) return;
        if (camp.FirstSpawn > 0) Return(camp); else Spawn(camp); // the script starts a late camp with the timer of a return
    }

    private void Return(MonsterCamp camp)
    {
        _healthBonus[camp.Number] += HealthPerRespawn;
        Spawn(camp);
    }

    /// <summary>For trials: a camp without the wait.</summary>
    public void SpawnNow(int number) => _world.Later(0, () => Appear(Camps[number - 1]));

    /// <summary>For the killer when the file says nothing, as those of the dragon and Baron Nashor: the default of CharacterDataArray::Add in the client.</summary>
    private const float KillerGold = 25;

    /// <summary>
    /// The script puts the second lizard of camp 1 in a wall. A video of October 2009 (Iqatz9bIzRA, version unknown) shows it here, measured to some 20 units
    /// against the bars of the other lizard. That it stood there in August is deduced.
    /// </summary>
    private static readonly Vector2 SecondLizard = new(3700, 7560);

    private void Spawn(MonsterCamp camp)
    {
        var number = Random.Shared.Next(camp.Groups.Length);
        var group = camp.Groups[number];
        for (var i = 0; i < group.Length; i++)
        {
            var character = group[i];
            var place = camp.Places[i];
            var home = _world.NearestFrom(_world.Nearest(new(camp.Places[0].X, camp.Places[0].Z)), camp.Number == 1 && i == 2 ? SecondLizard : new(place.X, place.Z), LeashRadius); // three of the places are in a wall
            var data = _data.Character(character);
            var mind = new MonsterMind(camp, $"{character}{camp.Number}.{number + 1}.{i + 1}", home, place.Y, _healthBonus[camp.Number]);
            var monster = new Unit(_world.NewId(), UnitKind.Monster, Team.Neutral, mind.Home, character, data)
            {
                MissileSpeed = _data.MissileSpeed(character),
                Monster = mind,
                Gold = data.Number("Data*GoldGivenOnDeath", KillerGold),
                Experience = ExperienceOf(character),
            };
            monster.MaxHealth += mind.HealthBonus;
            monster.Health = monster.MaxHealth;
            _world.AddMonster(monster);
        }
    }

    public void Died(Unit monster, Unit killer)
    {
        var data = _data.Character(monster.Character);
        _world.Spells.GiveToTeam(killer.Team, monster, data.Number("Data*GlobalGoldGivenOnDeath"), data.Number("Data*GlobalExpGivenOnDeath"));
        var camp = monster.Monster!.Camp;
        if (!_world.Units.Any(u => u.Monster?.Camp == camp && !u.IsDead)) _world.Later(camp.Respawn, () => Return(camp));
    }

    // Behaviour

    /// <summary>
    /// OnTakeDamage and LeashedCallForHelp: a monster at rest fights back when it or one of its camp is hurt. One that walks home, is taunted or afraid does not listen.
    /// That the call reaches the whole camp and no other is deduced: the function of the client takes the victim, the attacker and a number, and each monster holds the number of its camp.
    /// </summary>
    public void Hurt(Unit monster, Unit attacker)
    {
        if (attacker.Team == Team.Neutral) return;
        var camp = monster.Monster!.Camp;
        foreach (var unit in _world.Units)
        {
            if (unit.IsDead || unit.Monster is not { Mood: MonsterMood.Idle } mind || mind.Camp != camp || _world.Spells.Of(unit).IsLed) continue;
            mind.Mood = MonsterMood.Fighting;
            unit.Target = attacker;
            unit.NextThought = _world.Time;
        }
    }

    /// <summary>Called for each living monster several times a second: whom to attack, or whether to go home.</summary>
    public void Think(Unit monster)
    {
        var mind = monster.Monster!;
        Feel(monster, mind);
        if (mind.Mood == MonsterMood.Idle) return;
        if (mind.WasAfraid && _world.Time >= mind.NextWander) Wander(monster, mind);
        var away = Vector2.Distance(monster.Position, mind.Home);
        if (_world.Time >= mind.NextLeashCheck)
        {
            mind.NextLeashCheck = _world.Time + LeashPeriod;
            if (away > LeashRadius && mind.Mood != MonsterMood.GoingHome) { GoHome(monster); return; }
        }
        if (mind.Mood == MonsterMood.GoingHome)
        {
            if (monster.Path.Count > 0) return;
            if (away >= HomeReached) { GoHome(monster); return; }
            monster.Health = monster.MaxHealth;
            mind.Mood = MonsterMood.Idle;
            return;
        }
        if (mind.Mood == MonsterMood.Afraid) return;
        if (monster.Target is null || !_world.CanTarget(monster, monster.Target))
        {
            var reach = LeashRadius - away + monster.AttackRange / 2;
            monster.Target = _world.Units.Where(u => IsPrey(u) && _world.CanTarget(monster, u) && Vector2.Distance(u.Position, monster.Position) <= reach)
                .MinBy(u => Vector2.Distance(u.Position, monster.Position));
            if (monster.Target is null) { GoHome(monster); return; }
        }
        _world.Approach(monster, monster.Target);
    }

    /// <summary>
    /// OnFearBegin, OnFearEnd, OnTauntBegin and OnTauntEnd. Both also wake a monster at rest and call back one that walks home.
    /// Afterwards it fights: the one who taunted it, or whoever is near. Beyond the leash even a taunted one turns back.
    /// </summary>
    private void Feel(Unit monster, MonsterMind mind)
    {
        var fighter = _world.Spells.Of(monster);
        var isAfraid = fighter.Is("Feared");
        var taunter = isAfraid || !fighter.Is("Taunted") ? null : fighter.Buffs.FirstOrDefault(b => !b.Removed && b.Type == "BUFF_Taunt")?.Caster;
        if (isAfraid && !mind.WasAfraid)
        {
            mind.FearPlace = monster.Position;
            Wander(monster, mind);
        }
        else if (taunter is { IsDead: false } && taunter != mind.Taunter) Fight(MonsterMood.Taunted, taunter);
        else if (!isAfraid && mind.WasAfraid || taunter is null && mind.Taunter is not null) Fight(MonsterMood.Fighting, mind.Taunter ?? monster.Target);
        (mind.WasAfraid, mind.Taunter) = (isAfraid, taunter);

        void Fight(MonsterMood mood, Unit? target)
        {
            mind.Mood = mood;
            mind.NextLeashCheck = 0;
            _world.Halt(monster);
            monster.Target = target;
        }
    }

    private void Wander(Unit monster, MonsterMind mind)
    {
        mind.Mood = MonsterMood.Afraid;
        mind.NextWander = _world.Time + FearPeriod;
        if (!CanWalk(monster)) return;
        var target = monster.Target;
        var (y, x) = MathF.SinCos(Random.Shared.NextSingle() * MathF.Tau);
        _world.Walk(monster, _world.Nearest(mind.FearPlace + new Vector2(x, y) * FearWander * Random.Shared.NextSingle()));
        monster.Target = target;
    }

    /// <summary>Champions and what they summon. A guess: the script asks the server for any target, and what the server left out is not known.</summary>
    private static bool IsPrey(Unit unit) => unit.Kind == UnitKind.Hero || unit is { Kind: UnitKind.Minion, Birth: null };

    private bool CanWalk(Unit monster) => monster.Speed > 0 && _world.Spells.Of(monster).CanMove;

    private void GoHome(Unit monster)
    {
        monster.Monster!.Mood = MonsterMood.GoingHome;
        _world.StopAttack(monster);
        if (CanWalk(monster)) _world.Walk(monster, monster.Monster.Home);
    }
}
