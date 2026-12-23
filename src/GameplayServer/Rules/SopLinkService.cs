using Mgo2Server.GameplayServer.Match;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The room's SOP links: which players share their view of the field, and the salute
/// that joins them.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only the host decides a link.</b> A player's client writes nothing but its own
/// action, the state record <c>25 FF 00</c>; the host's manager
/// (<c>SopLink_HostTick</c>, ELF <c>0x81A028</c>) finds the team mates in front of it and
/// writes everyone's links (<see cref="SopLinkBodiesUtils"/>).
/// </para>
/// <para>
/// <b>The action reaches team mates ahead of the player:</b> within
/// <see cref="Reach"/> over the ground, <see cref="HeightReach"/> up or down and
/// <see cref="HalfArc"/> either side of its heading. Two players on their own take a new
/// link; a player on its own joins the other's; two links become one.
/// </para>
/// <para>
/// <b>A held pose links too</b>, on a shorter and wider reach (<see cref="PoseReach"/>,
/// <see cref="PoseHalfArc"/>) and for as long as it is held
/// (<see cref="SopLinkBodiesUtils.IsHeldPose"/>). <c>base-enemy-won-first-round</c> links
/// slots 2 and 3 on it 20 ms after slot 2 holds it, with no salute from either.
/// </para>
/// <para>
/// <b>A death leaves the link after a second</b>, a player that has not spawned has none,
/// and a link with one member left is no link. Sleep and stuns do not break it
/// (<c>sleep-by-sgmines</c> and <c>stun-by-knife</c> keep theirs through both).
/// </para>
/// <para>
/// <b>A link can be hacked</b> (<see cref="TryHack"/>), which shows its members to the
/// hacker's link. The hacks follow the links as their numbers change
/// (<see cref="SopHackTable"/>).
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class SopLinkService(ILogger<SopLinkService> logger)
{
    /// <summary>Distance over the ground the action reaches, in stage units.</summary>
    public const int Reach = 20_000;

    /// <summary>Height above or below the action reaches, in stage units.</summary>
    public const int HeightReach = 2_000;

    /// <summary>Half the arc ahead the action reaches: 30°, in 65536ths of a turn.</summary>
    public const int HalfArc = 0x1555;

    /// <summary>Distance over the ground the held pose reaches, in stage units.</summary>
    public const int PoseReach = 5_000;

    /// <summary>Half the arc ahead the held pose reaches: 45°, in 65536ths of a turn.</summary>
    public const int PoseHalfArc = 0x2000;

    /// <summary>Milliseconds a position record's held pose stands until the next record.</summary>
    private const int PoseMilliseconds = 250;

    /// <summary>Milliseconds a body lies before it leaves its link (300 of the host's ticks).</summary>
    public const int DownMilliseconds = 1_000;

    /// <summary>
    /// Milliseconds from the action's first record to the link, as measured on the
    /// players the reference host relayed.
    /// </summary>
    public const int EffectDelayMilliseconds = 500;

    /// <summary>Milliseconds the action goes on reaching for team mates.</summary>
    private const int EffectMilliseconds = 250;

    /// <summary>Milliseconds before a repeated record is a new action rather than the same one.</summary>
    private const int ActionMilliseconds = 1_200;

    private const byte SnakeRole = 0x00;

    private readonly Lock gate = new();
    private readonly byte[] links = AllAlone();
    private readonly SopHackTable hacks = new();
    private readonly long[] downSince = new long[SopLinkBodiesUtils.SlotCount];
    private readonly Dictionary<byte, long> actions = [];
    private readonly Dictionary<byte, long> poses = [];
    private IReadOnlyDictionary<byte, RuleParticipant> field = new Dictionary<byte, RuleParticipant>();
    private int rule = -1;

    /// <summary>The link list as the room's records carry it.</summary>
    /// <returns>The record body.</returns>
    public byte[] Body()
    {
        lock (gate)
        {
            return SopLinkBodiesUtils.Build(links);
        }
    }

    /// <summary>The hacked links as the room's records carry them.</summary>
    /// <returns>The record body.</returns>
    public byte[] HacksBody()
    {
        lock (gate)
        {
            return SopLinkBodiesUtils.BuildHacks(hacks.Entries());
        }
    }

    /// <summary>
    /// Hacks a player's link for another's (<c>SopLink_HackLinkOf</c>, ELF <c>0x819D90</c>).
    /// </summary>
    /// <param name="hacker">The hacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="duration">Milliseconds the hack lasts.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the link was not hacked yet and now is.</returns>
    public bool TryHack(byte hacker, byte victim, int duration, long now)
    {
        lock (gate)
        {
            // Neither the game's hold nor its scan hacks a victim of role 3 or 6.
            return field.ContainsKey(hacker)
                && field.TryGetValue(victim, out var player)
                && player.Role is not (0x03 or 0x06)
                && links[hacker] != SopLinkBodiesUtils.NoLink
                && links[victim] != SopLinkBodiesUtils.NoLink
                && hacks.TryAdd(links[victim], links[hacker], hacker, now + duration);
        }
    }

    /// <summary>A player's actor started the link action, or repeated its record.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void NoteAction(byte slot, long now)
    {
        lock (gate)
        {
            if (!actions.TryGetValue(slot, out var startedAt) || now - startedAt >= ActionMilliseconds)
            {
                actions[slot] = now;
            }
        }
    }

    /// <summary>A player's position record says it is holding the link pose.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void NotePose(byte slot, long now)
    {
        lock (gate)
        {
            poses[slot] = now;
        }
    }

    /// <summary>The player broke the action off before it reached anyone.</summary>
    /// <param name="slot">The player's slot.</param>
    public void CancelAction(byte slot)
    {
        lock (gate)
        {
            actions.Remove(slot);
        }
    }

    /// <summary>
    /// Whether two standing team mates could link and have not: what a bot asks before it
    /// turns to one.
    /// </summary>
    /// <param name="slot">The slot that would link.</param>
    /// <param name="other">The team mate.</param>
    /// <returns><c>true</c> when the action would join them, were they in reach.</returns>
    public bool CanJoin(byte slot, byte other)
    {
        lock (gate)
        {
            return field.TryGetValue(slot, out var player)
                && field.TryGetValue(other, out var mate)
                && AreLinkable(player, mate);
        }
    }

    /// <summary>Opens a round: nobody has spawned, so nobody has a link.</summary>
    /// <param name="roundRule">The round's rule.</param>
    public void Begin(int roundRule)
    {
        Reset();
        lock (gate)
        {
            rule = roundRule;
        }
    }

    /// <summary>Forgets every link, because the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            AllAlone().CopyTo(links, 0);
            hacks.Clear();
            Array.Clear(downSince);
            actions.Clear();
            poses.Clear();
            field = new Dictionary<byte, RuleParticipant>();
            rule = -1;
        }
    }

    /// <summary>Advances the links one beat.</summary>
    /// <param name="players">The round's players and bots.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void Advance(IReadOnlyList<RuleParticipant> players, long now)
    {
        ArgumentNullException.ThrowIfNull(players);
        lock (gate)
        {
            var previous = field;

            // Slot zero is the host's own seat, which the client has no player for.
            field = players
                .Where(player => player.Slot is > 0 and < SopLinkBodiesUtils.SlotCount)
                .GroupBy(player => player.Slot)
                .ToDictionary(group => group.Key, group => group.First());

            for (byte slot = 0; slot < SopLinkBodiesUtils.SlotCount; slot++)
            {
                AdvanceSlot(slot, isNew: !previous.ContainsKey(slot), now);
            }

            foreach (var (slot, startedAt) in actions.ToList())
            {
                var elapsed = now - startedAt;
                if (elapsed >= ActionMilliseconds)
                {
                    actions.Remove(slot);
                }
                else if (elapsed is >= EffectDelayMilliseconds and < EffectDelayMilliseconds + EffectMilliseconds
                    && field.TryGetValue(slot, out var player))
                {
                    Reaches(player, Reach, HalfArc);
                }
            }

            foreach (var (slot, heldAt) in poses.ToList())
            {
                if (now - heldAt >= PoseMilliseconds)
                {
                    poses.Remove(slot);
                }
                else if (field.TryGetValue(slot, out var player))
                {
                    Reaches(player, PoseReach, PoseHalfArc);
                }
            }

            DissolveSingles();
            hacks.Expire(links, now);
        }
    }

    private static byte[] AllAlone() =>
        [.. Enumerable.Range(0, SopLinkBodiesUtils.SlotCount).Select(slot => (byte)slot)];

    /// <summary>Whether the player's body is on the field: spawned, and with health.</summary>
    private static bool IsStanding(RuleParticipant player) => player.Alive && player.Position is not null;

    private void AdvanceSlot(byte slot, bool isNew, long now)
    {
        if (!field.TryGetValue(slot, out var player))
        {
            links[slot] = slot;
            downSince[slot] = 0;
            hacks.RemoveBy(slot);
            return;
        }

        if (IsStanding(player))
        {
            downSince[slot] = 0;
            if (links[slot] == SopLinkBodiesUtils.NoLink)
            {
                // A spawn ends the player's own hacks (SopLink_ResetSlot, ELF 0x819BD0).
                links[slot] = slot;
                hacks.RemoveBy(slot);
            }

            return;
        }

        if (downSince[slot] == 0)
        {
            downSince[slot] = now;
        }

        if (isNew || now - downSince[slot] >= DownMilliseconds)
        {
            links[slot] = SopLinkBodiesUtils.NoLink;
        }
    }

    /// <summary>Joins the player with every team mate its action reaches.</summary>
    private void Reaches(RuleParticipant player, int reach, int halfArc)
    {
        foreach (var mate in field.Values.OrderBy(mate => mate.Slot))
        {
            if (AreLinkable(player, mate) && IsAhead(player, mate, reach, halfArc))
            {
                Join(player.Slot, mate.Slot);
            }
        }
    }

    private bool AreLinkable(RuleParticipant player, RuleParticipant mate) =>
        MatchRuleUtils.HasTeams(rule)
        && player.Slot != mate.Slot
        && player.Team is { } team && team == mate.Team
        && IsStanding(player) && IsStanding(mate)
        && HasNanomachines(player) && HasNanomachines(mate)
        && links[player.Slot] != links[mate.Slot];

    /// <summary>
    /// Whether the character can link at all: the host leaves out roles 1, 3 and 6, and
    /// Sneaking's Snake.
    /// </summary>
    private bool HasNanomachines(RuleParticipant player) =>
        player.Role is not (0x01 or 0x03 or 0x06) && (player.Role != SnakeRole || rule != MatchRuleUtils.Sneaking);

    private static bool IsAhead(RuleParticipant player, RuleParticipant mate, int reach, int halfArc)
    {
        if (player.Position is not { } from || mate.Position is not { } to || Math.Abs(to.Y - from.Y) > HeightReach)
        {
            return false;
        }

        double deltaX = to.X - from.X;
        double deltaZ = to.Z - from.Z;
        if ((deltaX * deltaX) + (deltaZ * deltaZ) > (double)reach * reach)
        {
            return false;
        }

        var bearing = (int)Math.Round(Math.Atan2(deltaX, deltaZ) / Math.Tau * 0x10000);
        return Math.Abs((int)unchecked((short)(bearing - player.Heading))) <= halfArc;
    }

    private void Join(byte slot, byte mate)
    {
        var own = links[slot];
        var other = links[mate];
        if (own < SopLinkBodiesUtils.FirstSharedLink && other < SopLinkBodiesUtils.FirstSharedLink)
        {
            var shared = FirstFreeLink();
            Renumber(own, shared);
            Renumber(other, shared);
        }
        else if (other < SopLinkBodiesUtils.FirstSharedLink)
        {
            Renumber(other, own);
        }
        else
        {
            Renumber(own, other);
        }

        logger.LogDebug("Slot {Slot} linked with slot {Mate} on SOP link 0x{Link:x2}", slot, mate, links[slot]);
    }

    /// <summary>Gives a link's members, and the hacks by and on it, another number.</summary>
    private void Renumber(byte from, byte to)
    {
        links.AsSpan().Replace(from, to);
        hacks.Move(from, to);
    }

    /// <summary>The lowest shared number nobody holds; 24 slots never fill the forty of them.</summary>
    private byte FirstFreeLink()
    {
        var link = SopLinkBodiesUtils.FirstSharedLink;
        while (link < SopLinkBodiesUtils.LastSharedLink && links.Contains(link))
        {
            link++;
        }

        return link;
    }

    private void DissolveSingles()
    {
        for (byte slot = 0; slot < links.Length; slot++)
        {
            var link = links[slot];
            if (link is >= SopLinkBodiesUtils.FirstSharedLink and <= SopLinkBodiesUtils.LastSharedLink
                && links.Count(held => held == link) == 1)
            {
                Renumber(link, slot);
            }
        }
    }
}
