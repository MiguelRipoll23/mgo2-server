using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The state this host holds for each object of one kind, by the stream the object travels on.
/// </summary>
/// <remarks>
/// <b>An object lives as long as its stream's numbering.</b> The clients build their stage
/// again when they enter a generation and the stream restarts with it
/// (<see cref="MatchRecordSequenceService.ForgetReports"/>), so a state held from before the
/// restart belongs to an object that is gone and is replaced by a fresh one.
/// </remarks>
/// <typeparam name="TState">State of one object.</typeparam>
/// <param name="sequences">The streams' restart counts.</param>
public sealed class StageObjectTable<TState>(MatchRecordSequenceService sequences)
    where TState : class, new()
{
    private readonly Dictionary<ushort, (int Epoch, TState State)> states = [];

    /// <summary>The state of the object an identifier belongs to, built when it is new.</summary>
    /// <param name="identifier">Identifier of the object's stream, in any form.</param>
    /// <returns>The state.</returns>
    public TState Of(ushort identifier)
    {
        var wire = StageObjectIdentifiersUtils.WireOf(identifier);
        var epoch = sequences.EpochOf(wire);
        if (states.TryGetValue(wire, out var held) && held.Epoch == epoch)
        {
            return held.State;
        }

        var state = new TState();
        states[wire] = (epoch, state);
        return state;
    }

    /// <summary>Every object that has been spoken of and still stands.</summary>
    /// <returns>The identifiers and states.</returns>
    public IReadOnlyList<(ushort Identifier, TState State)> Snapshot() =>
    [
        .. states
            .Where(entry => entry.Value.Epoch == sequences.EpochOf(entry.Key))
            .Select(entry => (entry.Key, entry.Value.State)),
    ];

    /// <summary>Drops every object, because the room has emptied.</summary>
    public void Reset() => states.Clear();
}
