namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// The one-byte condition record (class <c>0x06</c> on the actor block's <c>+4</c>
/// identifier) that tells every client an actor is knocked out or asleep.
/// </summary>
/// <remarks>
/// <para>
/// <b>The pose draws the fall; this byte is the state the clients read.</b> The
/// working host writes <c>00</c> while a body is on its feet, and changes it on the
/// beat a knock-out starts and on the beat the body stands again:
/// </para>
/// <list type="bullet">
/// <item><c>a1</c> for an emptied-bar stun — <c>stun-by-knife</c> slot 1 t+76.68 to
/// 92.55, <c>stun-by-hitting-and-kicking</c> 41.07 to 56.04 and 64.44 to 79.41,
/// <c>stun-by-throwing-to-ground</c> 59.22 to 73.94, and every choke-out in
/// <c>cqc</c>. It goes back to <c>00</c> on the beat stamina reaches 250 and the
/// body writes its standing head. A blow that does not empty the bar (the first
/// throw in <c>stun-by-throwing-to-ground</c>) leaves it at <c>00</c>.</item>
/// <item><c>53</c> for a sleep — <c>sleep-by-sgmines</c> slot 2 t+119.06 to 145.26
/// and slot 1 from t+133.46, on the same beat as the <c>81 1b</c> fall.</item>
/// </list>
/// <para>
/// The low three bits are the kind and the rest a level, up to 30: how many times the
/// player pressed a button in the last 30 frames, which sets how fast it comes round
/// (<see cref="ActorStaminaRecoveryUtils"/>). A sleeping client writes
/// its own byte as <c>0x03 | level &lt;&lt; 3</c> (<c>different-explosives-mines-grenades-on-me</c>
/// slot 7 from t+83.29), the same low bits as the host's <c>53</c>, while a stun's
/// <c>a1</c> sets only bit zero. No capture here carries another condition, so the
/// host writes only these two.
/// </para>
/// </remarks>
public static class ActorConditionUtils
{
    /// <summary>A body on its feet.</summary>
    public const byte None = 0x00;

    /// <summary>A body whose emptied stamina bar holds it in the stun.</summary>
    public const byte Stunned = 0xa1;

    /// <summary>A body asleep on the floor.</summary>
    public const byte Sleeping = 0x53;

    /// <summary>The highest level.</summary>
    public const int MaximumLevel = 30;

    private const byte KindMask = 0x03;
    private const int LevelShift = 3;

    /// <summary>The level a knocked-out player's own record states.</summary>
    /// <param name="condition">The condition byte.</param>
    /// <returns>The level, or <c>null</c> when the player is on its feet.</returns>
    public static int? ReportedLevelOf(byte condition) =>
        (condition & KindMask) == 0 ? null : LevelOf(condition);

    /// <summary>The level in a condition byte.</summary>
    /// <param name="condition">The condition byte.</param>
    /// <returns>The level.</returns>
    public static int LevelOf(byte condition) => condition >> LevelShift;

    /// <summary>The level this host writes for a body it holds down itself.</summary>
    /// <param name="sleeping">Whether the body is asleep rather than stunned.</param>
    /// <returns>The level.</returns>
    public static int DefaultLevelOf(bool sleeping) => LevelOf(sleeping ? Sleeping : Stunned);

    /// <summary>The condition byte for a body.</summary>
    /// <param name="sleeping">Whether the body is asleep.</param>
    /// <param name="stunned">Whether an emptied bar holds the body in the stun.</param>
    /// <returns>The byte the condition record carries.</returns>
    public static byte Of(bool sleeping, bool stunned) =>
        sleeping ? Sleeping : stunned ? Stunned : None;
}
