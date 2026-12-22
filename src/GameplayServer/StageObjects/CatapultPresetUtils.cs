namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The directions each catapult of the game keeps, which a record names by number.
/// </summary>
/// <remarks>
/// They are the <c>-angles</c> option of the stage scripts' catapult command
/// (<c>stage/&lt;stage&gt;/scenerio/script.gcl</c>), read by <c>Catapult_Construct</c> (MGO2.ELF
/// 0x71EE90) as pairs of yaw and pitch in 1/65536 of a turn. A catapult's number is its place
/// in the script. No other stage has one.
/// </remarks>
public static class CatapultPresetUtils
{
    private static readonly Dictionary<(int Map, int Catapult), CatapultAim[]> Presets = new()
    {
        // n003a, Urban Ultimatum.
        [(3, 0)] = [new(5277, 15151), new(4337, -592)],

        // n004a, Gronznyj Grad.
        [(4, 0)] = [new(6000, -1090), new(4004, -8000)],
        [(4, 1)] = [new(4024, 7048), new(8191, -1103)],
    };

    /// <summary>The direction a preset stands for.</summary>
    /// <param name="map">Map id of the round.</param>
    /// <param name="catapult">Index of the catapult in its stage.</param>
    /// <param name="preset">Number of the preset.</param>
    /// <returns>The direction; straight ahead for a preset the catapult does not have, as in the client.</returns>
    public static CatapultAim AimOf(int map, int catapult, byte preset) =>
        Presets.TryGetValue((map, catapult), out var aims) && preset < aims.Length
            ? aims[preset]
            : default;
}
