using System.Numerics;
using Amberline.Beta2009;

/// <summary>Who stands in a cone or in the way of a missile, as the code of the beta's client finds them.</summary>
internal sealed partial class BetaChecks
{
    private void AreasOfTheClient()
    {
        // On each side: LineWidth, and the reach of the model: 56 for Ashe, 121 for Cho'Gath.
        foreach (var (champion, slot, enemy, width) in new[] { ("Sivir", 0, "Bowmaster", 90 + 55.9f), ("Sivir", 0, "GreenTerror", 90 + 120.8f), ("SadMummy", 0, "Bowmaster", 80 + 55.9f), ("FallenAngel", 0, "Bowmaster", 100 + 55.9f) })
            foreach (var isHit in new[] { true, false })
                Aside($"{champion}: the missile {(isHit ? "hits" : "misses")} {enemy} {(isHit ? "just inside" : "just outside")} its width", champion, slot, enemy, new(500, width + (isHit ? -4 : 4)), isHit);
        Aside("Sivir: the blade misses who stands behind her", "Sivir", 0, "Bowmaster", new(-40, 100), false);

        // The middle no farther than the cone is long, and the reach of the model outside its sides.
        foreach (var (champion, slot) in new[] { ("Annie", 1), ("Voidwalker", 2) })
        {
            Scene(champion); Learn(slot);
            var spell = _fighter.Slots[slot].Spell!;
            Aside($"{champion}: the cone reaches to its length", champion, slot, "Bowmaster", new(spell.ConeDistance - 5, 0), true);
            Aside($"{champion}: the cone goes no farther", champion, slot, "Bowmaster", new(spell.ConeDistance + 5, 0), false);
            var (sin, cos) = MathF.SinCos(spell.ConeAngle * MathF.PI / 180);
            foreach (var isHit in new[] { true, false })
                Aside($"{champion}: the side of the cone, {(isHit ? "touched" : "not touched")}", champion, slot, "Bowmaster", new Vector2(cos, sin) * 300 + new Vector2(-sin, cos) * (55.9f + (isHit ? -4 : 4)), isHit);
        }
    }

    /// <summary>Casts along the x axis at an enemy that stands at this place from the caster.</summary>
    private void Aside(string what, string champion, int slot, string enemy, Vector2 from, bool isHit)
    {
        Scene(champion, enemy: enemy); Learn(slot); _world.Spells.ConditionsMet = true; Wait(.5f);
        _hero.Position = _world.Nearest(new(5500, 5500)); _friend.Position = _hero.Position - new Vector2(1500, 0); _enemy.Position = _hero.Position + from;
        var hits = _seen.Hits.Count;
        _world.Spells.Request(_hero, slot, _hero.Position + new Vector2(600, 0), _hero.Position + new Vector2(600, 0), 0);
        Wait(.9f);
        check(what, Blows(hits, _enemy) > 0 == isHit, $"at {_enemy.Position - _hero.Position}");
    }
}
