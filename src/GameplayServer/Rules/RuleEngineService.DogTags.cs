using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>Sneaking's dog tags as the round's rule runs them, and the stage objects' beat.</summary>
/// <remarks>Split from <c>RuleEngineService.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>Milliseconds without a record after which a search is a new one.</summary>
    private const int SearchGapMilliseconds = 500;

    private readonly Dictionary<byte, (byte Victim, ActorMotion Motion, long StartedAt, long SeenAt)> bodySearches = [];

    /// <summary>Follows a player's own position records for the wake it may be giving.</summary>
    /// <param name="slot">Slot of the player that wrote it.</param>
    /// <param name="body">The position body.</param>
    public void NoteOwnPosition(byte slot, ReadOnlySpan<byte> body) =>
        wakes.Note(slot, body, GameClockUtils.NowMilliseconds);

    /// <summary>
    /// Reads a player's partner motion for a body search.
    /// </summary>
    /// <param name="slot">Slot of the player that plays it.</param>
    /// <param name="partner">The motion and the slot it names.</param>
    /// <returns><c>true</c> when it wakes or searches, and so holds nobody.</returns>
    public bool NotePartnerMotion(byte slot, CqcGrab partner)
    {
        ArgumentNullException.ThrowIfNull(partner);
        var now = GameClockUtils.NowMilliseconds;
        var isOpen = roundState.IsOpen && rule == MatchRuleUtils.Sneaking;
        if (isOpen && BodySearchUtils.IsPuttingDown(partner) && slot == sneaking.Snake)
        {
            dogTags.NoteSearch(slot, partner.HeldSlot);
        }

        if (isOpen && BodySearchUtils.TagMillisecondsOf(partner, slot == sneaking.Snake) is { } tagMilliseconds)
        {
            var startedAt = bodySearches.TryGetValue(slot, out var search)
                && search.Victim == partner.HeldSlot
                && search.Motion == partner.Motion
                && now - search.SeenAt < SearchGapMilliseconds
                    ? search.StartedAt
                    : now;
            bodySearches[slot] = (partner.HeldSlot, partner.Motion, startedAt, now);
            if (now - startedAt >= tagMilliseconds)
            {
                dogTags.NoteSearch(slot, partner.HeldSlot);
            }
        }

        return BodySearchUtils.IsWakeOrSearch(partner);
    }

    /// <summary>Applies a peer's dog tag request.</summary>
    /// <param name="identifier">Identifier it travelled under.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="peer">Endpoint of that peer.</param>
    /// <param name="body">The request.</param>
    /// <param name="position">Where that player stands, in stage units.</param>
    /// <returns>The records the room is owed on the tags' stream.</returns>
    public IReadOnlyList<byte[]> RequestDogTag(
        ushort identifier,
        byte slot,
        string peer,
        byte[] body,
        RuleStagePoint? position) =>
        dogTags.Receive(identifier, slot, peer, body, position);

    /// <summary>Starts a round's tags.</summary>
    private void BeginDogTags()
    {
        bodySearches.Clear();
        dogTags.Begin();
    }

    /// <summary>Runs one beat of the tags and scores what happened.</summary>
    private List<RuleRecord> AdvanceDogTags(IReadOnlyList<RuleParticipant> players, long now, ref bool scoreChanged)
    {
        var (bodies, events) = dogTags.Advance(players, sneaking.Snake, now);
        foreach (var (searcher, victim) in events.Searches)
        {
            scoreChanged |= score.NoteBodySearch(searcher, victim);
        }

        foreach (var (collector, victim) in events.Collections)
        {
            scoreChanged |= score.NoteDogTag(collector, victim);
        }

        return [.. bodies.Select(body => new RuleRecord(RuleRecordStream.DogTags, 0, body))];
    }

    /// <summary>
    /// Whether Snake's side has collected the tags the stage asks for. The number is the
    /// stage script's and no setting of the room (<c>SneManager_CheckRoundOver</c>,
    /// MGO2.ELF 0x78E348).
    /// </summary>
    private bool HasSnakeEveryDogTag() => dogTags.SnakeTotal >= SneakingRuleService.StageDogTags;

    /// <summary>Runs one beat of the stage's usable objects.</summary>
    private IEnumerable<Shared.Types.UdpMessage> AdvanceStageObjects(IReadOnlyList<RuleParticipant> players, long now) =>
        stageObjects
            .Advance(
                players.Select(player => player.Slot).ToHashSet(),
                players.Where(player => player.Alive).Select(player => player.Slot).ToHashSet(),
                now)
            .Select(record => Shared.Types.UdpMessage.Create(record.Identifier, record.Body));
}
