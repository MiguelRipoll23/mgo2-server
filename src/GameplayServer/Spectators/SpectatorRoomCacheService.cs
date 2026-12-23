using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.GameplayServer.StageObjects;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>
/// The room as its records have left it, kept so a spectator who arrives while a round plays
/// is written the state every player already holds.
/// </summary>
/// <remarks>
/// A player who joins late is served by the join's own run, which seats it. A spectator has
/// no seat, so it is written the latest copy of each record instead, in the order they were
/// written: a later record can overlap an earlier one, and replaying them in order gives the
/// same result the players' clients reached.
/// </remarks>
/// <param name="objects">The objects lying in the round.</param>
/// <param name="dogTags">The round's dog tags, whose records only say what changed.</param>
public sealed class SpectatorRoomCacheService(SpectatorObjectCacheService objects, DogTagService dogTags)
{
    private readonly Dictionary<string, (long Order, UdpMessage Message)> records = [];
    private long nextOrder;

    /// <summary>Keeps what one record of the room says, if it is state.</summary>
    /// <param name="message">Record the room was written.</param>
    public void Note(UdpMessage message)
    {
        if (SpectatorObjectCacheService.IsObjectRecord(message.Type))
        {
            objects.Note(message);
            return;
        }

        var (kind, key) = SpectatorRecordKeyUtils.KeyOf(message);
        switch (kind)
        {
            case SpectatorRecordKeyKind.Retained:
                Keep(key, message);
                break;
            case SpectatorRecordKeyKind.Removal:
                records.Remove(key);
                break;
            case SpectatorRecordKeyKind.RunOpening:
                ClearRound();
                Keep(key, message);
                break;
        }
    }

    /// <summary>The room's state as records, in the order a spectator has to read them.</summary>
    public IReadOnlyList<UdpMessage> Snapshot() =>
    [
        .. records.Values.OrderBy(entry => entry.Order).Select(entry => entry.Message),
        .. objects.Records(),
        .. dogTags.State() is { } state
            ? [FrameBuilderUtility.MessageOf(StageObjectIdentifiersUtils.DogTagIdentifiers[0], state)]
            : Array.Empty<UdpMessage>(),
    ];

    /// <summary>Forgets the room.</summary>
    public void Clear()
    {
        records.Clear();
        objects.Clear();
    }

    private void Keep(string key, UdpMessage message) => records[key] = (nextOrder++, message);

    private void ClearRound()
    {
        objects.Clear();
        foreach (var key in records.Keys
            .Where(key => key.StartsWith(SpectatorRecordKeyUtils.RoundPrefix, StringComparison.Ordinal))
            .ToList())
        {
            records.Remove(key);
        }
    }
}
