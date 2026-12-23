using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Turns the holds and scans the players' own records carry into SOP hacks.
/// </summary>
/// <remarks>
/// A client sends no request to hack: its position record names the motion and the enemy
/// (<c>Player_SendPositionRecord</c>, ELF <c>0x811AB0</c>), repeats both for as long as the
/// hold lasts, and the host makes the hack out of them once per hold.
/// </remarks>
/// <param name="sopLinks">The room's links, which hold the hacks.</param>
/// <param name="skillLevels">The players' skills.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class SopHackService(
    SopLinkService sopLinks,
    PlayerSkillLevelService skillLevels,
    ILogger<SopHackService> logger)
{
    /// <summary>Milliseconds without a record after which a hold is a new one.</summary>
    private const int HoldGapMilliseconds = 500;

    private sealed record Hold(byte Victim, bool IsScan, bool HasHacked, long SeenAt);

    private readonly Lock gate = new();
    private readonly Dictionary<byte, Hold> holds = [];

    /// <summary>Forgets the holds under way.</summary>
    public void Reset()
    {
        lock (gate)
        {
            holds.Clear();
        }
    }

    /// <summary>Follows a player's hold or scan of an enemy, and hacks when it reaches that point.</summary>
    /// <param name="hacker">Slot of the player.</param>
    /// <param name="partner">The motion and the slot it names.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when it made a new hack.</returns>
    public bool Note(byte hacker, CqcGrab partner, long now)
    {
        ArgumentNullException.ThrowIfNull(partner);
        var victim = partner.HeldSlot;
        var isScan = SopHackUtils.IsScan(partner);
        lock (gate)
        {
            var hasHacked = holds.TryGetValue(hacker, out var hold)
                && hold.Victim == victim && hold.IsScan == isScan
                && now - hold.SeenAt < HoldGapMilliseconds
                && hold.HasHacked;
            var duration = hasHacked || !SopHackUtils.Hacks(partner) ? 0 : DurationOf(hacker, victim, isScan);
            holds[hacker] = new Hold(victim, isScan, hasHacked || duration > 0, now);
            if (duration == 0 || !sopLinks.TryHack(hacker, victim, duration, now))
            {
                return false;
            }
        }

        logger.LogDebug("Slot {Hacker} hacked the SOP of slot {Victim} with {Motion}", hacker, victim, partner.Motion);
        return true;
    }

    private int DurationOf(byte hacker, byte victim, bool isScan) => isScan
        ? SopHackUtils.ScanMilliseconds
        : SopHackUtils.HoldMilliseconds(
            skillLevels.LevelOf(hacker, SkillIdentifier.Scanning),
            skillLevels.LevelOf(hacker, SkillIdentifier.ScanningEx) > 0,
            skillLevels.LevelOf(victim, SkillIdentifier.SopJamming));
}
