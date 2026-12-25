using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;    /// <summary>
    /// The two orderings a beat's records obey: how often an actor's state is written,
    /// and where a death's feed sits inside its victim's turn.
    /// </summary>
/// <remarks>
/// <b>Both are measured against `.pcapngs/actions/actions.pcapng` and both differ
/// from a per-beat writer.</b> The reference writes an idle actor's standing state
/// once a second and an acting one's on every beat; it writes a death's vitals
/// zero, then the feed, then the victim's block. This host wrote the state on every
/// beat and put the feed in front of the whole block, and the two are what the
/// client's actor table and its kill log are built from.
/// </remarks>
public sealed partial class BotActorPublishService
{
    /// <summary>
    /// Interval between an idle actor's standing state records: the reference's
    /// cadence for a body doing nothing.
    /// </summary>
    private const int StateIntervalMilliseconds = 1_000;

    /// <summary>
    /// Standing records written on consecutive beats when a body stops acting. Real
    /// players write four before the once-a-second cadence; without them the client held
    /// the gun on the last aim point for up to a second after the bot had turned away.
    /// </summary>
    private const int StandingStatesAfterActing = 4;

    /// <summary>
    /// Whether this beat writes the actor's state record, advancing the deadline it
    /// stores.
    /// </summary>
    /// <remarks>
    /// <b>Measured.</b> `actions.pcapng` writes the three-byte `00 ff 00` 7,974
    /// times against 39,693 acting records across 592 s — about one a second per
    /// idle actor — where this host wrote the standing form on every beat (16,770
    /// against 11,947). An actor with a target, or one a client is holding, keeps
    /// the per-beat cadence; everything else waits for its second.
    /// </remarks>
    /// <param name="body">The actor whose state is due.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the state record rides this beat.</returns>
    private static bool PublishesState(BotBodyState body, long now, bool roundPlaying = true)
    {
        // **A hit's own beat is forced, not the whole flinch.** `NoteHit` zeroes
        // `NextStateMilliseconds`, so the blow's beat carries a state even though a
        // sleeping or stunned body otherwise keeps the reference's once-a-second
        // standing record: `sleep-by-sgmines` writes 25 states against 983 vitals
        // records for the same 24 seconds.
        //
        // **The result screens hold no action.** `rounded-ended-by-reaching-tickets-limit`
        // writes its actor's state once a second through them (`0x004d` class `01`,
        // t+166 to t+204) and no acting form at all; this host kept a bot's target
        // through the screens and wrote its acting state on all thirty beats a second.
        var acting = roundPlaying
            && (body.TargetSlot != BotBodyState.NoTarget
                || body.HeldBySlot != BotBodyState.NoTarget
                || body.Tactics.Action == Rules.RuleBotAction.Defusing
                || body.ReloadUntilMilliseconds > now
                || body.RecoverUntilMilliseconds > now
                || (BotSimulationService.IsLinking(body, now)
                    && body.Tactics.LinkUntilMilliseconds - now
                        > BotSimulationService.LinkMilliseconds - BotSimulationService.LinkPublishMilliseconds));
        if (acting)
        {
            body.StandingStatesOwed = StandingStatesAfterActing;
        }
        else if (body.StandingStatesOwed > 0)
        {
            body.StandingStatesOwed--;
        }
        else if (now < body.NextStateMilliseconds)
        {
            return false;
        }

        body.NextStateMilliseconds = now + StateIntervalMilliseconds;
        return true;
    }

    /// <summary>
    /// Interval between a bot's unchanged weapon pair and condition records.
    /// </summary>
    private const int GearIntervalMilliseconds = 1_000;

    /// <summary>
    /// Drops the weapon pair and condition records from a bot's block unless they
    /// changed or their second is out.
    /// </summary>
    /// <remarks>
    /// <b>Measured.</b> <c>rounded-ended-by-reaching-tickets-limit</c> writes its
    /// actor's weapon pair (<c>0x0051</c> class <c>04</c>) 1.43 times a second and its
    /// condition (class <c>06</c>) 1.12 times through a played round, and once a second
    /// each through the result screens, against 30 a second for its position and
    /// aim. This host wrote both on every beat for every bot: with fifteen bots, 900
    /// records a second the reference has no counterpart for.
    /// </remarks>
    /// <param name="block">The bot's block as built.</param>
    /// <param name="gearIdentifier">Identifier the two records travel under.</param>
    /// <param name="body">The bot's body, which holds the cadence.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The block, with the two records only when they are due.</returns>
    private static IReadOnlyList<UdpMessage> WithGearCadence(
        IReadOnlyList<UdpMessage> block,
        ushort gearIdentifier,
        BotBodyState body,
        long now)
    {
        static bool IsGear(UdpMessage record, ushort identifier) =>
            record.Type == identifier
            && record.Flags is BotActorRecordUtils.WeaponPairAttributeClass
                or BotActorRecordUtils.ConditionAttributeClass;

        var gear = string.Concat(block
            .Where(record => IsGear(record, gearIdentifier))
            .Select(record => Convert.ToHexString(record.Body)));
        if (gear != body.LastPublishedGear || now >= body.NextGearMilliseconds)
        {
            body.LastPublishedGear = gear;
            body.NextGearMilliseconds = now + GearIntervalMilliseconds;
            return block;
        }

        return [.. block.Where(record => !IsGear(record, gearIdentifier))];
    }

    /// <summary>
    /// Whether this beat writes a body's vitals, and advances their deadline.
    /// </summary>
    /// <remarks>
    /// <b>A knocked-out body's vitals are continuous.</b> The reference writes the
    /// victim's two-byte vitals as stamina climbs: <c>sleep-by-sgmines</c> writes 983
    /// of them for slot 2 between t+121 and t+146, and <c>stun-by-knife</c> writes
    /// 828 for slot 1 between t+76 and t+93, against one state record a second. This
    /// host wrote one vitals record a second, so the client saw the stun bar move
    /// only once a second while the body was down.
    /// </remarks>
    /// <param name="body">The actor whose vitals are due.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the vitals record rides this beat.</returns>
    private static bool PublishesVitals(BotBodyState body, long now)
    {
        var knockedOut = body.Sleeping || body.StunnedUntilMilliseconds > now;
        if (!knockedOut
            && body.Health == body.LastPublishedHealth
            && now < body.NextVitalsMilliseconds)
        {
            return false;
        }

        body.LastPublishedHealth = body.Health;
        body.NextVitalsMilliseconds = knockedOut ? now : now + VitalsIntervalMilliseconds;
        return true;
    }

    /// <summary>
    /// Writes a death's records in the reference's order inside its victim's turn:
    /// the vitals zero, the feed, and then the victim's block.
    /// </summary>
    /// <remarks>
    /// `.pcapngs/actions/actions.pcapng` at t+43.29 writes the vitals zero at record
    /// 8, `09 16 04` at 10 and `00 ff 00` at 11; at t+49.71 the zero at 13,
    /// `09 08 07` at 15 and the state at 16. This host wrote the feed in front of the
    /// whole block, so the client handled a kill feed for a death it had not been
    /// told about yet, and the log entry that names the killer is only built while
    /// the victim is still standing.
    /// </remarks>
    /// <param name="records">The beat's records, appended to.</param>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="body">The victim's body.</param>
    /// <param name="feed">The feed due for this victim, or a default when none is.</param>
    /// <param name="placed">Victims this beat has already written a turn for.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>
    /// <c>true</c> when the zero above is this beat's vitals record and the block
    /// must not repeat it, which is what the reference does.
    /// </returns>
    private static bool WriteDeathTurn(
        List<UdpMessage> records,
        MatchRecordGenerationUtils generation,
        BotBodyState body,
        (byte Victim, UdpMessage Record) feed,
        HashSet<byte> placed,
        long now)
    {
        if (feed.Record is null)
        {
            return false;
        }

        records.Add(new UdpMessage(
            (ushort)(BotActorRecordUtils.StateIdentifierOf(generation, body.SessionSlot) + 1),
            3,
            BotActorRecordUtils.VitalsAttributeClass,
            [
                (byte)Math.Clamp((int)body.Health, 0, (int)BotBodyState.MaximumVitals),
                (byte)body.Stamina,
            ]));
        records.Add(feed.Record);
        placed.Add(body.SessionSlot);

        body.LastPublishedHealth = body.Health;
        body.NextVitalsMilliseconds = now + VitalsIntervalMilliseconds;
        return true;
    }
}
