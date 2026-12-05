using System.Collections.Concurrent;
using System.Threading.Channels;
using Mgo2Server.Shared.InternalGrpc.Contracts;

namespace Mgo2Server.Http.Coordination;

/// <summary>
/// One connected dedicated gameplay server: the stream commands are written to,
/// and the commands still waiting for the answer the server sends back up it.
/// </summary>
/// <remarks>
/// Only the pump that owns the stream writes to it, so commands wait in a queue
/// instead of racing for the writer.
/// </remarks>
/// <param name="characterName">Character the server registered with.</param>
public sealed class GameplayConnection(string characterName)
{
    private readonly Channel<GameplayCommand> outgoing = Channel.CreateBounded<GameplayCommand>(
        new BoundedChannelOptions(16)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });

    private readonly ConcurrentDictionary<long, TaskCompletionSource<GameplayCommandResult>> pending = [];
    private long lastCorrelation;

    /// <summary>Character the server registered with.</summary>
    public string CharacterName { get; } = characterName;

    /// <summary>Commands waiting to be written to the stream.</summary>
    public ChannelReader<GameplayCommand> Outgoing => outgoing.Reader;

    /// <summary>Queues a command and returns the task that completes with its answer.</summary>
    /// <param name="command">Command to send; its correlation identifier is set here.</param>
    /// <returns>The server's answer, or a task that never completes if the stream ends first.</returns>
    public Task<GameplayCommandResult> Send(GameplayCommand command)
    {
        command.CorrelationIdentifier = Interlocked.Increment(ref lastCorrelation);
        var source = new TaskCompletionSource<GameplayCommandResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        pending[command.CorrelationIdentifier] = source;

        if (!outgoing.Writer.TryWrite(command))
        {
            pending.TryRemove(command.CorrelationIdentifier, out _);
            source.TrySetCanceled();
        }

        return source.Task;
    }

    /// <summary>Hands a server's answer to the command that waits for it.</summary>
    /// <param name="result">Answer the server sent.</param>
    public void Complete(GameplayCommandResult result)
    {
        if (pending.TryRemove(result.CorrelationIdentifier, out var source))
        {
            source.TrySetResult(result);
        }
    }

    /// <summary>Ends the queue and cancels every command still waiting.</summary>
    public void Close()
    {
        outgoing.Writer.TryComplete();
        foreach (var source in pending.Values)
        {
            source.TrySetCanceled();
        }

        pending.Clear();
    }
}
