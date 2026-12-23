using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>Who a beat's dog tags are scored for.</summary>
/// <param name="Searches">Each search that made a tag fall.</param>
/// <param name="Collections">Each tag Snake collected.</param>
public sealed record DogTagEvents(
    IReadOnlyList<(byte Searcher, byte Victim)> Searches,
    IReadOnlyList<(byte Collector, byte Victim)> Collections);

/// <summary>
/// The host's half of the dog tags: where each one lies or who carries it, and Sneaking's
/// drop, collection and total.
/// </summary>
/// <remarks>
/// <para>
/// <b>A tag falls out of a body search and Snake collects it by standing on it.</b> The search
/// is the waking motion played over a knocked-out enemy: at its keyframe the game's host
/// raises the event that drops the victim's tag, when the searcher is on Snake's side
/// (<c>Match_HandlePlayerEvent</c>, MGO2.ELF 0x74DEE0, event 8). A victim drops one tag until
/// it dies or its client asks to be let drop again.
/// </para>
/// <para>
/// The tag can be collected a second after it fell. Snake falling sets his side's total back
/// to zero.
/// </para>
/// </remarks>
/// <param name="snapshots">Slots already sent the stream's snapshot.</param>
public sealed class DogTagService(SyncedTableSnapshotService snapshots)
{
    /// <summary>Tags a stage holds at once, as the captured snapshot states it.</summary>
    private const byte TagCount = 5;

    /// <summary>Sides that have a total.</summary>
    private const int Sides = 4;

    /// <summary>The most a side's total reads.</summary>
    private const byte MaximumTotal = 0x8F;

    /// <summary>Milliseconds a fallen tag lies before it can be collected.</summary>
    private const int PickupDelayMilliseconds = 1_000;

    /// <summary>Squared distance Snake collects a tag from: 800 stage units.</summary>
    private const double CollectDistanceSquared = 640_000;

    private readonly DogTag?[] tags = new DogTag?[TagCount];
    private readonly byte[] totals = new byte[Sides];
    private readonly HashSet<byte> dropped = [];
    private readonly Queue<(byte Searcher, byte Victim)> searches = new();
    private int nextSerial;
    private (byte Slot, bool Alive)? lastSnake;

    /// <summary>The tags Snake's side has collected.</summary>
    public int SnakeTotal => totals[SneakingRuleService.SnakeTeam];

    /// <summary>
    /// The tags and totals as they stand, for a reader that has no slot of its own, or
    /// <c>null</c> while there is nothing to tell.
    /// </summary>
    public byte[]? State() =>
        Standing().Any() || totals.Any(total => total > 0)
            ? DogTagBodiesUtils.Snapshot(DogTagBodiesUtils.OnFloor, Standing(), TagCount, totals)
            : null;

    /// <summary>Starts a round: no tag lies anywhere and no side has one.</summary>
    public void Begin()
    {
        Array.Clear(tags);
        Array.Clear(totals);
        dropped.Clear();
        searches.Clear();
        nextSerial = 0;
        lastSnake = null;
    }

    /// <summary>Notes that a player searched another one, for the next beat to judge.</summary>
    /// <param name="searcher">Slot that searched.</param>
    /// <param name="victim">Slot that was searched.</param>
    public void NoteSearch(byte searcher, byte victim)
    {
        if (searcher != victim && !dropped.Contains(victim) && !searches.Contains((searcher, victim)))
        {
            searches.Enqueue((searcher, victim));
        }
    }

    /// <summary>Applies a peer's request.</summary>
    /// <param name="identifier">Identifier it travelled under.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="peer">Endpoint of that peer.</param>
    /// <param name="body">The request.</param>
    /// <param name="position">Where that player stands.</param>
    /// <returns>The records the room is owed.</returns>
    public IReadOnlyList<byte[]> Receive(
        ushort identifier,
        byte slot,
        string peer,
        ReadOnlySpan<byte> body,
        RuleStagePoint? position)
    {
        if (body.Length < 2)
        {
            return [];
        }

        switch (body[0])
        {
            case DogTagBodiesUtils.RequestSnapshot when body[1] == slot && snapshots.TryClaim(identifier, slot, peer):
                return [DogTagBodiesUtils.Snapshot(slot, Standing(), TagCount, totals)];

            case DogTagBodiesUtils.RequestRearm when body[1] == slot:
                dropped.Remove(slot);
                return [];

            case DogTagBodiesUtils.RequestPickup when body.Length >= 3 && body[1] == slot && TagAt(body[2]) is { } tag:
                if (tag.Holder == DogTagBodiesUtils.OnFloor)
                {
                    tags[body[2]] = tag with { Holder = slot };
                }

                return [DogTagBodiesUtils.PickedUp(body[2], slot)];

            case DogTagBodiesUtils.RequestDrop when TagAt(body[1]) is { } carried:
                if (carried.Holder == slot)
                {
                    carried = carried with
                    {
                        Holder = DogTagBodiesUtils.OnFloor,
                        Position = position ?? carried.Position,
                    };
                    tags[body[1]] = carried;
                }

                return [DogTagBodiesUtils.PutDown(body[1], carried.Position)];

            default:
                return [];
        }
    }

    /// <summary>Runs one beat of Sneaking's tags.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="snake">Snake's slot, or <c>null</c>.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The records the room is owed, and what is scored.</returns>
    public (IReadOnlyList<byte[]> Records, DogTagEvents Events) Advance(
        IReadOnlyList<RuleParticipant> players,
        byte? snake,
        long now)
    {
        var records = new List<byte[]>();
        var bySlot = players.GroupBy(player => player.Slot).ToDictionary(group => group.Key, group => group.First());
        dropped.RemoveWhere(slot => !bySlot.TryGetValue(slot, out var player) || !player.Alive);
        RemoveLostTags(bySlot, records);
        ResetWhenSnakeFell(bySlot, snake, records);

        var searched = new List<(byte, byte)>();
        while (searches.TryDequeue(out var search))
        {
            if (bySlot.TryGetValue(search.Searcher, out var searcher)
                && bySlot.TryGetValue(search.Victim, out var victim)
                && searcher.Team == SneakingRuleService.SnakeTeam
                && Drop(victim, records, now))
            {
                searched.Add(search);
            }
        }

        var collected = new List<(byte, byte)>();
        if (snake is { } slot && bySlot.TryGetValue(slot, out var collector) && collector.Alive)
        {
            Collect(collector, records, collected, now);
        }

        return (records, new DogTagEvents(searched, collected));
    }

    private IEnumerable<(byte Index, DogTag Tag)> Standing()
    {
        for (byte index = 0; index < tags.Length; index++)
        {
            if (tags[index] is { } tag)
            {
                yield return (index, tag);
            }
        }
    }

    private DogTag? TagAt(byte index) => index < tags.Length ? tags[index] : null;

    /// <summary>Takes away the tags whose carrier fell or left.</summary>
    private void RemoveLostTags(Dictionary<byte, RuleParticipant> players, List<byte[]> records)
    {
        foreach (var (index, tag) in Standing().ToList())
        {
            if (tag.Holder != DogTagBodiesUtils.OnFloor
                && !(players.TryGetValue(tag.Holder, out var holder) && holder.Alive))
            {
                tags[index] = null;
                records.Add(DogTagBodiesUtils.Removed(index));
            }
        }
    }

    /// <summary>Sets his side's total back to zero when Snake falls or gives the part up.</summary>
    private void ResetWhenSnakeFell(Dictionary<byte, RuleParticipant> players, byte? snake, List<byte[]> records)
    {
        (byte Slot, bool Alive)? current = snake is { } slot
            ? (slot, players.TryGetValue(slot, out var player) && player.Alive)
            : null;
        if (lastSnake is { Alive: true } last && (current?.Slot != last.Slot || current is not { Alive: true }))
        {
            totals[SneakingRuleService.SnakeTeam] = 0;
            records.Add(DogTagBodiesUtils.Total((byte)SneakingRuleService.SnakeTeam, 0));
        }

        lastSnake = current;
    }

    private bool Drop(RuleParticipant victim, List<byte[]> records, long now)
    {
        if (!victim.Alive
            || victim.Position is not { } position
            || victim.Team is not { } team
            || team == SneakingRuleService.SnakeTeam
            || !dropped.Add(victim.Slot))
        {
            return false;
        }

        var index = Array.IndexOf(tags, null);
        if (index < 0)
        {
            index = Standing().MinBy(entry => entry.Tag.Serial).Index;
            records.Add(DogTagBodiesUtils.Removed((byte)index));
        }

        var tag = new DogTag(
            ++nextSerial,
            victim.Slot,
            (byte)team,
            DogTagBodiesUtils.OnFloor,
            position,
            now);
        tags[index] = tag;
        records.Add(DogTagBodiesUtils.Dropped((byte)index, tag));
        return true;
    }

    private void Collect(
        RuleParticipant snake,
        List<byte[]> records,
        List<(byte, byte)> collected,
        long now)
    {
        if (snake.Position is not { } at)
        {
            return;
        }

        foreach (var (index, tag) in Standing().ToList())
        {
            if (tag.Holder != DogTagBodiesUtils.OnFloor
                || now - tag.DroppedAt < PickupDelayMilliseconds
                || !IsInReach(at, tag.Position))
            {
                continue;
            }

            tags[index] = null;
            totals[SneakingRuleService.SnakeTeam] =
                (byte)Math.Min(totals[SneakingRuleService.SnakeTeam] + 1, MaximumTotal);
            records.Add(DogTagBodiesUtils.Collected(snake.Slot, index));
            collected.Add((snake.Slot, tag.Victim));
        }
    }

    private static bool IsInReach(RuleStagePoint from, RuleStagePoint to)
    {
        double x = from.X - to.X;
        var y = (from.Y - to.Y) * 0.5;
        double z = from.Z - to.Z;
        return (x * x) + (y * y) + (z * z) < CollectDistanceSquared;
    }
}
