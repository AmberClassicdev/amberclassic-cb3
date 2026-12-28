namespace Amberline.Beta2009;

/// <summary>
/// How far a unit reaches from its middle for a missile that flies along a line, and for the sides of a cone. The client works it out from the model
/// at rest: (width + depth) / 4, times SkinScale (RecalcBoundBox, read at 0x7241c0). It is not the PathfindingCollisionRadius of the file. The numbers
/// were measured on the models of the beta.
/// </summary>
internal static class ModelRadius
{
    private static readonly Dictionary<string, float> Measured = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ancientgolem"] = 112.9f, ["annie"] = 36.3f, ["armordillo"] = 69.4f, ["armsmaster"] = 86.7f, ["bantamtrap"] = 39.2f, ["bear"] = 93.7f,
        ["blue_minion_basic"] = 50.7f, ["blue_minion_mechcannon"] = 83f, ["blue_minion_mechmelee"] = 101f, ["blue_minion_wizard"] = 50.7f,
        ["bowmaster"] = 55.9f, ["cardmaster"] = 42.2f, ["chaosturretgiant"] = 116.5f, ["chaosturretnormal"] = 103.1f, ["chaosturretshrine"] = 110.2f,
        ["chaosturrettutorial"] = 119.1f, ["chaosturretworm"] = 119.1f, ["chaosturretworm2"] = 119.1f, ["chemicalman"] = 53.4f,
        ["chronokeeper"] = 67.2f, ["cryophoenix"] = 90f, ["darkchampion"] = 85.4f, ["dragon"] = 161.2f, ["evelynn"] = 70.8f, ["fallenangel"] = 75.2f,
        ["fiddlesticks"] = 83.6f, ["gemknight"] = 70.8f, ["giantwolf"] = 88.6f, ["golem"] = 90.3f, ["greenterror"] = 120.8f, ["iceblock"] = 9.3f,
        ["jackinthebox"] = 8.3f, ["judicator"] = 71f, ["lesserwraith"] = 61.1f, ["lich"] = 79.8f, ["lizard"] = 75.6f, ["lizardelder"] = 96.7f,
        ["masteryi"] = 62.5f, ["minotaur"] = 85f, ["orderturretangel"] = 100.7f, ["orderturretdragon"] = 112f, ["orderturretnormal"] = 121.2f,
        ["orderturretnormal2"] = 121.2f, ["orderturretshrine"] = 110.2f, ["orderturrettutorial"] = 121.2f, ["permission"] = 67.1f, ["pirate"] = 52.1f,
        ["rebirthegg"] = 56.5f, ["red_minion_basic"] = 53.9f, ["red_minion_mechcannon"] = 75.7f, ["red_minion_mechmelee"] = 93.4f,
        ["red_minion_mechrange"] = 74.8f, ["red_minion_wizard"] = 51.9f, ["ryze"] = 66f, ["sadmummy"] = 48.8f, ["sightward"] = 42.6f,
        ["sion"] = 88.5f, ["sivir"] = 50f, ["soraka"] = 58.4f, ["summoner_rider_chaos"] = 65.5f, ["summoner_rider_order"] = 79.9f,
        ["summonerbeacon"] = 37.6f, ["teemo"] = 51.1f, ["tristana"] = 52.9f, ["tutorial_blue_minion_basic"] = 50.7f,
        ["tutorial_blue_minion_wizard"] = 50.7f, ["tutorial_red_minion_basic"] = 53.9f, ["tutorial_red_minion_wizard"] = 51.9f, ["twitch"] = 99.1f,
        ["voidwalker"] = 63.5f, ["wolf"] = 64.9f, ["wolfman"] = 83.6f, ["worm"] = 138.5f, ["wraith"] = 82.5f, ["yeti"] = 78.7f,
        ["younglizard"] = 54.4f,
    };

    public static float Of(Unit unit) => Measured.TryGetValue(unit.Character, out var radius) ? radius : unit.Radius;
}
