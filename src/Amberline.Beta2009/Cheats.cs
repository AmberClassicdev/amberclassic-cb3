using System.Globalization;
using System.Numerics;

namespace Amberline.Beta2009;

/// <summary>
/// Commands typed in the chat of a game, for games against bots only: whoever calls this has checked that. They are ours, not of 2009.
/// The client keeps for itself whatever starts with /h, /n, /ann or /anim, and the whole words /c /crit /d /dance /j /joke /l /laugh /r /react /t /taunt:
/// no command here may have such a name. /help gets through only when it is sent to all.
/// A "!" serves as well as a "/": on a French keyboard no key gives a "/" in this game.
/// </summary>
internal sealed class Cheats(World world)
{
    private const float UsualGold = 5000, MostGold = 99999;
    private readonly Dictionary<Team, uint> _maps = [];

    /// <summary>What the player reads, and what the others of the team are told when something changed.</summary>
    public sealed record Answer(string[] Lines, string? Done = null)
    {
        public Answer(string line, string? done = null) : this([line], done) { }
    }

    /// <summary>The chat box holds six lines, no more. The player reads them with the sign that was typed.</summary>
    public static readonly string[] Help =
    [
        "/gold: 5000 gold. /gold 800: that much.",
        "/level: one level more. /level 18: up to that level.",
        "/full: full health and mana.",
        "/cooldown: no cooldowns, on or off.",
        "/god: no damage, on or off.",
        "/map: see the whole map, on or off.",
    ];

    /// <summary>
    /// The client asks Windows for the character of a key, Shift included, and then applies Shift once more as on an American keyboard (r3dConvertToKey).
    /// So the digits of a French one come out as the first signs with Shift, and as the second ones without. "&amp;" and "(" alone are taken for those with Shift.
    /// </summary>
    private const string WithShift = ")!@#$%^&*(", WithoutShift = "à&é\"'(-è_ç";

    private static int? Number(string word)
    {
        foreach (var signs in new[] { "0123456789", WithShift, WithoutShift })
            if (word.All(signs.Contains)) return int.TryParse(string.Concat(word.Select(c => signs.IndexOf(c))), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
        return null;
    }

    /// <summary>Whether a line is a command: any word after a "/", but only a known one after a "!", which may also begin an ordinary line.</summary>
    public static bool IsCommand(string text) => text[0] == '/' || text[0] == '!' && Known.Contains(text[1..].Split(' ')[0]);

    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase) { "cheats", "cheat", "help", "gold", "level", "lvl", "full", "cooldown", "cooldowns", "cd", "god", "map" };

    public Answer Run(Unit hero, string text)
    {
        var answer = Obey(hero, '/' + text[1..]);
        return answer with { Lines = [.. answer.Lines.Select(l => l.Replace('/', text[0]))] };
    }

    private Answer Obey(Unit hero, string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var fighter = world.Spells.Of(hero);
        int? number = null;
        if (words.Length > 1)
        {
            number = Number(words[1]);
            if (number is null) return new($"\"{words[1]}\" is not a number.");
        }
        switch (words[0].ToLowerInvariant())
        {
            case "/cheats" or "/cheat" or "/help": return new(Help);
            case "/gold":
                var gold = Math.Min(number ?? UsualGold, MathF.Floor(MostGold - fighter.Gold));
                if (gold < 1) return new(number == 0 ? "Give a number above 0." : "You have as much gold as you can carry.");
                world.Spells.GiveGold(hero, hero, gold);
                return new($"{gold:0} gold added.", $"{gold:0} gold");
            case "/level" or "/lvl":
                if (fighter.Level >= Fighter.MaxLevel) return new($"You are at level {Fighter.MaxLevel}, the highest.");
                var level = Math.Min(number ?? fighter.Level + 1, Fighter.MaxLevel);
                if (level <= fighter.Level) return new($"You are at level {fighter.Level} already.");
                world.Spells.RaiseTo(hero, level);
                return new($"You are now level {level}.", $"level {level}");
            case "/full":
                if (hero.IsDead) return new("Not while you are dead.");
                (hero.Health, fighter.Mana) = (hero.MaxHealth, fighter.MaxMana);
                return new("Health and mana are full.", "full health and mana");
            case "/cooldown" or "/cooldowns" or "/cd":
                world.Spells.SetNoCooldowns(hero, !fighter.HasNoCooldowns);
                return fighter.HasNoCooldowns ? new("Your spells have no cooldowns. /cooldown again to stop.", "no cooldowns") : new("Your spells have cooldowns again.", "no cooldowns, off");
            case "/god":
                hero.IsProtected = !hero.IsProtected;
                return hero.IsProtected ? new("Nothing hurts you now. /god again to stop.", "no damage") : new("You can be hurt again.", "no damage, off");
            case "/map":
                if (_maps.Remove(hero.Team, out var eye)) { world.RemoveEye(eye); return new("The fog is back.", "whole map, off"); }
                _maps[hero.Team] = world.AddEye(hero.Team, null, new Vector2(7000, 7000), 20000, 1e6f, showsHidden: false);
                return new("Your team sees the whole map. /map again to stop.", "whole map");
            default: return new("Unknown command. Type /cheats for the list.");
        }
    }
}
