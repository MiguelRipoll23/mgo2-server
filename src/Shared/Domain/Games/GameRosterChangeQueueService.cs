using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>What changed in a room.</summary>
public enum GameRosterChangeKind
{
    /// <summary>A player took a seat. A room opens with its host taking one.</summary>
    PlayerJoined,

    /// <summary>A player gave up a seat.</summary>
    PlayerLeft,

    /// <summary>The room was deleted, with everybody in it.</summary>
    Closed,
}

/// <summary>One change of a room that was written to the database.</summary>
/// <param name="GameIdentifier">Identifier of the room.</param>
/// <param name="Kind">What changed.</param>
/// <param name="CharacterIdentifier">Character that joined or left, or 0 when the room closed.</param>
public sealed record GameRosterChange(
    int GameIdentifier,
    GameRosterChangeKind Kind,
    int CharacterIdentifier = 0);

/// <summary>
/// The changes this process made to the rooms and has yet to report to the HTTP API.
/// <see cref="GameService"/> fills it and the coordination stream of the process drains it.
/// </summary>
/// <remarks>
/// A change waits here while there is no stream, and leaves the queue only once it was sent.
/// The queue is bounded and drops what does not fit, because a room must never wait for the API.
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class GameRosterChangeQueueService(ILogger<GameRosterChangeQueueService> logger)
{
    private const int Capacity = 1024;

    // A full queue refuses the new change instead of dropping the oldest one, which may be
    // the one being sent. In wait mode TryWrite says so rather than waiting.
    private readonly Channel<GameRosterChange> changes = Channel.CreateBounded<GameRosterChange>(
        new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });

    /// <summary>Queues a change.</summary>
    /// <param name="change">Change that was written.</param>
    public void Report(GameRosterChange change)
    {
        if (!changes.Writer.TryWrite(change))
        {
            logger.LogDebug("The room change queue is full; {Change} was dropped", change);
        }
    }

    /// <summary>Sends the changes in order until the token is cancelled or sending one fails.</summary>
    /// <param name="sendAsync">Sends one change.</param>
    /// <param name="cancellationToken">Token that stops the loop.</param>
    public async Task ForwardAsync(
        Func<GameRosterChange, CancellationToken, Task> sendAsync,
        CancellationToken cancellationToken)
    {
        while (await changes.Reader.WaitToReadAsync(cancellationToken))
        {
            while (changes.Reader.TryPeek(out var change))
            {
                await sendAsync(change, cancellationToken);
                changes.Reader.TryRead(out _);
            }
        }
    }
}
