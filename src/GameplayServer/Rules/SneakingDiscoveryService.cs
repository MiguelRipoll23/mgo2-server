using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The discovery that a hit on a sneaker causes: the countdown during which the camouflage
/// of the discovered players does not work.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host only counts; the clients turn the camouflage off.</b> Every client reads the
/// seconds left from the round's state block and shows the discovered players until they
/// reach zero, so the host writes each second down to the zero.
/// </para>
/// <para>
/// <b>Sneaking.</b> An enemy's hit on Snake starts ten seconds
/// (<c>SneManager_RaiseAlert</c>, ELF <c>0x78E850</c>). Hits on the Mk. II start nothing.
/// <b>Team Sneaking.</b> A defender's hit on any member of the sneaking team discovers the
/// whole team for five seconds (<c>TeamSneaking_OnHitRaiseAlert</c>, <c>0x76B3D0</c>;
/// <c>-TSneAlertSec 5</c>). <b>Stealth Deathmatch.</b> A hit reveals the player it landed
/// on for five seconds, each player on a timer of their own
/// (<c>StealthDeathmatch_OnHitReveal</c>, <c>0x769A08</c>).
/// </para>
/// <para>
/// A hit during a countdown starts it over without counting as another discovery, and does
/// not change who the "!" is drawn over.
/// </para>
/// </remarks>
public sealed class SneakingDiscoveryService
{
    /// <summary>Write offset of the first player's timer in Stealth Deathmatch.</summary>
    private const int PlayerTimersOffset = 0x3f;

    /// <summary>Write offset of the seconds left of the alert.</summary>
    private const int AlertSecondsOffset = 0x57;

    /// <summary>Write offset of the player who made the discovery.</summary>
    private const int DiscovererOffset = 0x58;

    private const int SnakeAlertMilliseconds = 10_000;
    private const int TeamAlertMilliseconds = 5_000;
    private const int RevealMilliseconds = 5_000;

    private readonly Dictionary<int, Countdown> countdowns = [];
    private readonly List<RuleRecord> pending = [];
    private bool snakeSpottedThisLife;

    /// <summary>Starts a round with nobody discovered.</summary>
    public void Reset()
    {
        countdowns.Clear();
        pending.Clear();
        snakeSpottedThisLife = false;
    }

    /// <summary>Notes that Snake went down: the next discovery is the first of a new life.</summary>
    public void NoteSnakeDown() => snakeSpottedThisLife = false;

    /// <summary>Takes an enemy's hit on Snake.</summary>
    /// <param name="attacker">The slot that hit Snake.</param>
    /// <param name="now">The time, in monotonic milliseconds.</param>
    /// <returns>What the hit counts as.</returns>
    public SneakingDiscovery DiscoverSnake(byte attacker, long now)
    {
        if (!Start(AlertSecondsOffset, attacker, SnakeAlertMilliseconds, now))
        {
            return SneakingDiscovery.None;
        }

        if (snakeSpottedThisLife)
        {
            return SneakingDiscovery.Spotted;
        }

        snakeSpottedThisLife = true;
        return SneakingDiscovery.FirstOfLife;
    }

    /// <summary>Takes a defender's hit on a member of the sneaking team.</summary>
    /// <param name="attacker">The defender's slot.</param>
    /// <param name="now">The time, in monotonic milliseconds.</param>
    /// <returns>What the hit counts as.</returns>
    public SneakingDiscovery DiscoverTeam(byte attacker, long now) =>
        Start(AlertSecondsOffset, attacker, TeamAlertMilliseconds, now)
            ? SneakingDiscovery.Spotted
            : SneakingDiscovery.None;

    /// <summary>Takes a hit on a player of Stealth Deathmatch.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The slot the hit reveals.</param>
    /// <param name="now">The time, in monotonic milliseconds.</param>
    public void RevealPlayer(byte attacker, byte victim, long now) =>
        Start(PlayerTimersOffset + victim, attacker, RevealMilliseconds, now);

    /// <summary>Whether the alert of Sneaking or Team Sneaking runs.</summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while it does.</returns>
    public bool IsAlert(long now) =>
        countdowns.TryGetValue(AlertSecondsOffset, out var alert) && alert.EndsAt > now;

    /// <summary>The players Stealth Deathmatch's countdowns give away.</summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>Their slots.</returns>
    public IReadOnlySet<byte> RevealedSlots(long now) => countdowns
        .Where(entry => entry.Key is >= PlayerTimersOffset and < AlertSecondsOffset && entry.Value.EndsAt > now)
        .Select(entry => (byte)(entry.Key - PlayerTimersOffset))
        .ToHashSet();

    /// <summary>Counts the discoveries down.</summary>
    /// <param name="now">The time, in monotonic milliseconds.</param>
    /// <returns>The state writes owed: every second that passed, down to the zero.</returns>
    public List<RuleRecord> Advance(long now)
    {
        List<RuleRecord> records = [.. pending];
        pending.Clear();
        foreach (var (offset, countdown) in countdowns.ToList())
        {
            var seconds = SecondsLeft(countdown.EndsAt, now);
            if (seconds == countdown.Published)
            {
                continue;
            }

            records.Add(Write(offset, seconds));
            if (seconds == 0)
            {
                countdowns.Remove(offset);
            }
            else
            {
                countdowns[offset] = countdown with { Published = seconds };
            }
        }

        return records;
    }

    /// <summary>Starts a countdown, or starts a running one over.</summary>
    /// <returns><c>true</c> when nothing was counting before.</returns>
    private bool Start(int offset, byte attacker, int milliseconds, long now)
    {
        var endsAt = now + milliseconds;
        if (countdowns.TryGetValue(offset, out var running))
        {
            countdowns[offset] = running with { EndsAt = endsAt };
            return false;
        }

        var seconds = SecondsLeft(endsAt, now);
        countdowns[offset] = new Countdown(endsAt, seconds);

        // The recorded host writes both alert bytes in one record: `02 57 02 05 <slot>`.
        if (offset == AlertSecondsOffset)
        {
            pending.Add(Write(offset, seconds, attacker));
        }
        else
        {
            pending.Add(Write(DiscovererOffset, attacker));
            pending.Add(Write(offset, seconds));
        }

        return true;
    }

    private static byte SecondsLeft(long endsAt, long now) =>
        (byte)Math.Max(0, (endsAt - now + 999) / 1_000);

    private static RuleRecord Write(int offset, params byte[] values) =>
        new(RuleRecordStream.Operations, 0, MatchRecordBodiesUtils.StateWrite(offset, values));

    /// <summary>A running countdown.</summary>
    /// <param name="EndsAt">When it runs out.</param>
    /// <param name="Published">The seconds the room was last told.</param>
    private readonly record struct Countdown(long EndsAt, byte Published);
}
