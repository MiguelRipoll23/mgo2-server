using Mgo2Server.GameplayServer.Rules;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The SOP link half of a bot's tick: when it salutes a team mate to join its link.
/// </summary>
/// <remarks>
/// <para>
/// <b>The reference host's bots link as soon as they stand by a team mate</b>: at the
/// round's open, after a respawn, and whenever one they are not linked with is near. The
/// action is the state record <c>25 FF 00</c>, written on about five beats, and it ends
/// about 1.1 s later on <c>00 FF 00</c>. What it joins is the room's to decide
/// (<see cref="SopLinkService"/>), exactly as for a player's.
/// </para>
/// <para>
/// **[I]** the distance a bot links from, its waits, and players going before bots: the
/// captures show when bots link, not why.
/// </para>
/// </remarks>
public sealed partial class BotSimulationService
{
    /// <summary>How long the action holds a bot, in milliseconds.</summary>
    internal const int LinkMilliseconds = 1_100;

    /// <summary>How long the action's record rides every beat before it falls to the standing cadence.</summary>
    internal const int LinkPublishMilliseconds = 170;

    /// <summary>Distance a bot links a team mate from: well inside the action's own reach.</summary>
    private const float LinkDistance = 8_000f;

    private const int FirstLinkMinimumMilliseconds = 400;
    private const int FirstLinkMaximumMilliseconds = 2_500;
    private const int LinkWaitMinimumMilliseconds = 4_000;
    private const int LinkWaitMaximumMilliseconds = 8_000;

    /// <summary>
    /// Starts or continues the bot's link action, and says whether it takes the beat.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="body">Its body.</param>
    /// <param name="actors">Every actor in the room.</param>
    /// <param name="isFree">Whether the bot has no enemy, is not under fire and may act.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the bot stands in the action.</returns>
    private bool AdvanceLink(
        BotParticipant bot,
        BotBodyState body,
        IReadOnlyList<BotActorView> actors,
        bool isFree,
        long now)
    {
        var tactics = body.Tactics;
        if (tactics.LinkUntilMilliseconds != 0 && (!isFree || now >= tactics.LinkUntilMilliseconds))
        {
            // The action's end owes the client the standing state on this beat.
            if (now < tactics.LinkUntilMilliseconds)
            {
                sopLinks.CancelAction(bot.SessionSlot);
            }

            tactics.LinkUntilMilliseconds = 0;
            body.NextStateMilliseconds = 0;
        }

        if (!isFree)
        {
            return false;
        }

        if (tactics.LinkUntilMilliseconds != 0)
        {
            body.Moving = false;
            return true;
        }

        // The first wait keeps a side that spawned together from saluting as one.
        if (tactics.NextLinkMilliseconds == 0)
        {
            tactics.NextLinkMilliseconds =
                now + Random.Shared.Next(FirstLinkMinimumMilliseconds, FirstLinkMaximumMilliseconds);
            return false;
        }

        if (now < tactics.NextLinkMilliseconds || LinkPartnerOf(bot, body, actors) is not { } partner)
        {
            return false;
        }

        tactics.LinkUntilMilliseconds = now + LinkMilliseconds;
        tactics.NextLinkMilliseconds =
            now + Random.Shared.Next(LinkWaitMinimumMilliseconds, LinkWaitMaximumMilliseconds);
        body.NextStateMilliseconds = 0;
        body.ClearRoute();
        body.Moving = false;
        body.Yaw = BotLocomotionService.YawTowards(partner.X - body.X, partner.Z - body.Z);
        sopLinks.NoteAction(bot.SessionSlot, now);
        return true;
    }

    /// <summary>The nearest team mate the bot could link with, players before bots.</summary>
    private BotActorView? LinkPartnerOf(BotParticipant bot, BotBodyState body, IReadOnlyList<BotActorView> actors)
    {
        float DistanceTo(BotActorView actor) =>
            MathF.Sqrt(MathF.Pow(actor.X - body.X, 2) + MathF.Pow(actor.Z - body.Z, 2));

        return actors
            .Where(actor => actor.SessionSlot != bot.SessionSlot
                && DistanceTo(actor) <= LinkDistance
                && MathF.Abs(actor.Y - body.Y) <= SopLinkService.HeightReach / 2f
                && sopLinks.CanJoin(bot.SessionSlot, actor.SessionSlot))
            .OrderBy(actor => actor.IsBot)
            .ThenBy(DistanceTo)
            .FirstOrDefault();
    }

    /// <summary>Whether the body's state record is the link action this beat.</summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the action holds it and nothing has interrupted it.</returns>
    internal static bool IsLinking(BotBodyState body, long now) =>
        body.Tactics.LinkUntilMilliseconds > now
        && !body.IsDead && !body.Sleeping && !body.HitReacting
        && body.StunnedUntilMilliseconds <= now
        && body.TargetSlot == BotBodyState.NoTarget
        && body.HeldPose is null && body.HeldBySlot == BotBodyState.NoTarget;
}
