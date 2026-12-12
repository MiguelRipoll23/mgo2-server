using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The one ordered loop the gameplay server's room work runs on.
/// </summary>
/// <remarks>
/// <para>
/// <b>Reading the socket and handling what it read are two jobs.</b> The receive
/// loop only takes datagrams off the socket and queues them here; this loop handles
/// them one at a time, in arrival order, exactly as the receive loop did when it
/// awaited each one itself. A handler that waits (a join's database reads) no
/// longer leaves the socket unread while it does.
/// </para>
/// <para>
/// <b>Work that changes the room from elsewhere is queued here too.</b> The session
/// reaper runs on a timer, and it used to drop a peer's room state on that timer's
/// thread while a datagram from the same peer could be halfway through dispatch.
/// Queued here, it runs between two datagrams and never during one, and anything
/// received after the reap is handled after it — the order it had before.
/// </para>
/// <para>
/// The queue is bounded and the receive side waits when it is full, which leaves
/// datagrams in the socket's own buffer: the back-pressure the socket applied when
/// the receive loop handled each datagram itself.
/// </para>
/// </remarks>
/// <param name="handleDatagram">Handler a queued datagram is given to.</param>
/// <param name="logger">Logger of the host.</param>
/// <param name="logPrefix">Prefix of the server, so a line names its port.</param>
public sealed class GameplayLoopService(
    Func<byte[], IPEndPoint, Task> handleDatagram,
    ILogger logger,
    string logPrefix)
{
    /// <summary>How many items the loop holds before the receive side waits.</summary>
    public const int Capacity = 4096;

    private readonly Channel<GameplayWorkItem> work = Channel.CreateBounded<GameplayWorkItem>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

    /// <summary>Queues a datagram, waiting while the loop is full.</summary>
    /// <param name="datagram">Datagram as it arrived; the loop owns it from here.</param>
    /// <param name="remote">Endpoint it arrived from.</param>
    /// <param name="cancellationToken">Token that stops the wait.</param>
    public ValueTask PostDatagramAsync(byte[] datagram, IPEndPoint remote, CancellationToken cancellationToken) =>
        work.Writer.WriteAsync(new GameplayWorkItem(datagram, remote, null), cancellationToken);

    /// <summary>
    /// Queues work that changes the room, to run between two datagrams. It never
    /// blocks the caller, which may be a timer's thread.
    /// </summary>
    /// <param name="action">Work to run on the loop.</param>
    public void Post(Action action)
    {
        var item = new GameplayWorkItem(null, null, action);
        if (work.Writer.TryWrite(item))
        {
            return;
        }

        _ = PostLaterAsync(item);
    }

    /// <summary>Stops taking work; the loop ends once what is queued has run.</summary>
    public void Complete() => work.Writer.TryComplete();

    /// <summary>Runs queued work in order until <see cref="Complete"/> is called.</summary>
    public async Task RunAsync()
    {
        await foreach (var item in work.Reader.ReadAllAsync())
        {
            try
            {
                if (item.Action is { } action)
                {
                    action();
                }
                else
                {
                    await handleDatagram(item.Datagram!, item.Remote!);
                }
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "[{LogPrefix}] Gameplay loop work failed", logPrefix);
            }
        }
    }

    private async Task PostLaterAsync(GameplayWorkItem item)
    {
        try
        {
            await work.Writer.WriteAsync(item);
        }
        catch (ChannelClosedException)
        {
            // The host is stopping and nothing is left to run it.
        }
    }

    /// <summary>A datagram to handle, or an action to run.</summary>
    private readonly record struct GameplayWorkItem(byte[]? Datagram, IPEndPoint? Remote, Action? Action);
}
