using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Takes the bots' SOP down the way a player's client does for its own player: the
/// destabilizer for a whole side, and Liquid Ocelot's GOP for the enemies it reaches.
/// </summary>
/// <remarks>
/// A player's client staggers its own player and writes the motion in the position record.
/// A bot has no client, so its half is this host's. What the outage does to the body is
/// <see cref="BotOutageState"/>.
/// </remarks>
/// <param name="locomotion">Holds the bots' bodies.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotOutageService(BotLocomotionService locomotion, ILogger<BotOutageService> logger)
{
    /// <summary>The destabilizer's outage: 25 s by default (<c>BaseConfig_ReadOptions</c>, ELF <c>0x75B150</c>).</summary>
    public const int DestabilizerMilliseconds = 25_000;

    /// <summary>The GOP's outage: 10 s by default (<c>BaseConfig_ReadOptions</c>).</summary>
    public const int DollMilliseconds = 10_000;

    /// <summary>
    /// How far over or under the attacker the GOP still takes a player's SOP down, in stage
    /// units (<c>PlayerHealth_ReactToDamage</c>, ELF <c>0x8278E8</c>).
    /// </summary>
    public const float DollHeightReach = 3_500f;

    /// <summary>A destabilizer went off against a side.</summary>
    /// <param name="slots">The slots of that side.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void NoteDestabilizer(IEnumerable<byte> slots, long now)
    {
        foreach (var slot in slots)
        {
            Start(slot, DestabilizerMilliseconds, now);
        }
    }

    /// <summary>The GOP of an enemy hit a slot.</summary>
    /// <param name="slot">The slot, which may be a player's.</param>
    /// <param name="attackerHeight">
    /// The height the attacker's position record is written at, in stage units, or
    /// <c>null</c> when it is not known.
    /// </param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void NoteDoll(byte slot, float? attackerHeight, long now)
    {
        if (attackerHeight is { } height
            && locomotion.Bodies.FirstOrDefault(body => body.SessionSlot == slot) is { } body
            && MathF.Abs(height - (body.Y + BotPositionBodiesUtils.WireHeightOffset)) > DollHeightReach)
        {
            return;
        }

        Start(slot, DollMilliseconds, now);
    }

    private void Start(byte slot, int milliseconds, long now)
    {
        if (locomotion.Bodies.FirstOrDefault(body => body.SessionSlot == slot) is not { IsDead: false } body)
        {
            return;
        }

        body.Tactics.Outage.Start(milliseconds, now);
        logger.LogDebug("Bot in slot {BotSlot} lost its SOP for {Milliseconds} ms", slot, milliseconds);
    }
}
