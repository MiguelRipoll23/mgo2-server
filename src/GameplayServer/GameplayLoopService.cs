using System.Net;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The gameplay server's inbound dispatcher: it takes the datagrams the receive loop
/// read and hands each to its peer's own ordered lane.
/// </summary>
/// <remarks>
/// <para>
/// <b>Reading the socket and handling what it read are two jobs.</b> The receive
/// loop only takes datagrams off the socket and queues them here, so a handler that
/// waits never leaves the socket unread.
/// </para>
/// <para>
/// <b>Order is kept per peer, never across the room.</b> The protocol orders a
/// peer's own records (its frame counter, its streams) and nothing between two
/// peers. Each remote endpoint therefore has a lane that handles its datagrams one
/// at a time, in arrival order, and the lanes run side by side on the game thread.
/// A handler that has to wait for something only its own peer needs — that peer's
/// first profile read, a bot it is making room for — holds that peer's lane and no
/// other: the rest of the room's movement, vitals and acknowledgements keep flowing.
/// A handler that does not wait runs at once, so a room whose handlers are all
/// in memory is handled in exactly the arrival order it was before.
/// </para>
/// <para>
/// <b>Work that changes a peer's state from elsewhere joins that peer's lane.</b>
/// The session reaper's drop runs on the lane of the endpoint the session is filed
/// under, between two of that peer's datagrams and never during one.
/// </para>
/// <para>
/// The intake is bounded, and so is what the lanes hold between them. When the
/// lanes hold <see cref="Capacity"/> datagrams the dispatcher stops reading the
/// intake, the intake fills, and the receive side waits, which leaves datagrams in
/// the socket's own buffer: the same back-pressure a single queue applied.
/// </para>
/// <para>
/// <b>What is waiting is handled in pool order.</b> The client's own host empties its socket
/// once per tick (<c>receive_p2p_datagrams</c>, <c>0x2620D8</c>), files each datagram with the
/// peer it is from, and then drains the peers in the order of their pool slots
/// (<c>P2P_EventList_DrainSlotQueues</c>, <c>0x27AD98</c>), the order it also sends in. The
/// game thread sleeps between ticks, so what this dispatcher finds waiting is what arrived
/// since the last one; it is handed out by pool slot, each peer's own in arrival order, and
/// an endpoint without a slot comes last, as a handshake does there.
/// </para>
/// </remarks>
/// <param name="handleDatagram">Handler a queued datagram is given to.</param>
/// <param name="poolSlotOf">Pool slot of the peer a lane belongs to, or <c>null</c> when it has none.</param>
/// <param name="logger">Logger of the host.</param>
/// <param name="logPrefix">Prefix of the server, so a line names its port.</param>
public sealed class GameplayLoopService(
    Func<byte[], IPEndPoint, Task> handleDatagram,
    Func<string, int?> poolSlotOf,
    ILogger logger,
    string logPrefix)
{
    /// <summary>How many items the lanes hold between them before the dispatcher waits.</summary>
    public const int Capacity = 4096;

    private readonly Channel<GameplayWorkItem> intake = Channel.CreateBounded<GameplayWorkItem>(
        new BoundedChannelOptions(Capacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

    private readonly Dictionary<string, Queue<GameplayWorkItem>> lanes = [];
    private int pending;
    private TaskCompletionSource? spaceFreed;
    private TaskCompletionSource? lanesIdle;

    /// <summary>The key of the lane a remote endpoint's datagrams run on.</summary>
    /// <param name="remote">Endpoint a datagram arrived from.</param>
    /// <returns>The endpoint as "address:port", the form a session is filed under.</returns>
    public static string LaneKey(IPEndPoint remote) => $"{remote.Address}:{remote.Port}";

    /// <summary>Queues a datagram, waiting while the intake is full.</summary>
    /// <param name="datagram">Datagram as it arrived; the loop owns it from here.</param>
    /// <param name="remote">Endpoint it arrived from.</param>
    /// <param name="cancellationToken">Token that stops the wait.</param>
    public ValueTask PostDatagramAsync(byte[] datagram, IPEndPoint remote, CancellationToken cancellationToken) =>
        intake.Writer.WriteAsync(new GameplayWorkItem(LaneKey(remote), datagram, remote, null), cancellationToken);

    /// <summary>
    /// Queues work on a peer's lane, to run between two of its datagrams. It never
    /// blocks the caller.
    /// </summary>
    /// <param name="laneKey">The peer's endpoint as "address:port".</param>
    /// <param name="action">Work to run on the lane.</param>
    public void Post(string laneKey, Action action)
    {
        var item = new GameplayWorkItem(laneKey, null, null, action);
        if (intake.Writer.TryWrite(item))
        {
            return;
        }

        _ = PostLaterAsync(item);
    }

    /// <summary>Stops taking work; the loop ends once every lane has run what it holds.</summary>
    public void Complete() => intake.Writer.TryComplete();

    /// <summary>Hands queued work to the lanes until <see cref="Complete"/> is called.</summary>
    public async Task RunAsync()
    {
        var waiting = new List<GameplayWorkItem>();
        while (await intake.Reader.WaitToReadAsync())
        {
            waiting.Clear();
            while (waiting.Count < Capacity && intake.Reader.TryRead(out var item))
            {
                waiting.Add(item);
            }

            // The sort keeps the arrival order of the items it finds equal.
            foreach (var item in waiting.OrderBy(item => poolSlotOf(item.Lane) ?? int.MaxValue))
            {
                if (pending >= Capacity)
                {
                    spaceFreed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    await spaceFreed.Task;
                }

                Enqueue(item);
            }
        }

        if (pending > 0)
        {
            lanesIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await lanesIdle.Task;
        }
    }

    private void Enqueue(GameplayWorkItem item)
    {
        pending++;
        if (lanes.TryGetValue(item.Lane, out var lane))
        {
            // The lane is running; it reaches this item after the ones before it.
            lane.Enqueue(item);
            return;
        }

        lane = new Queue<GameplayWorkItem>();
        lane.Enqueue(item);
        lanes[item.Lane] = lane;
        _ = RunLaneAsync(item.Lane, lane);
    }

    private async Task RunLaneAsync(string key, Queue<GameplayWorkItem> lane)
    {
        while (lane.TryDequeue(out var item))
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
                logger.LogWarning(exception, "[{LogPrefix}] Gameplay lane {Lane} work failed", logPrefix, key);
            }
            finally
            {
                Finished();
            }
        }

        lanes.Remove(key);
    }

    private void Finished()
    {
        pending--;
        if (pending < Capacity && spaceFreed is { } space)
        {
            spaceFreed = null;
            space.TrySetResult();
        }

        if (pending == 0 && lanesIdle is { } idle)
        {
            lanesIdle = null;
            idle.TrySetResult();
        }
    }

    private async Task PostLaterAsync(GameplayWorkItem item)
    {
        try
        {
            await intake.Writer.WriteAsync(item);
        }
        catch (ChannelClosedException)
        {
            // The host is stopping and nothing is left to run it.
        }
    }

    /// <summary>A datagram to handle, or an action to run, on one peer's lane.</summary>
    private readonly record struct GameplayWorkItem(
        string Lane,
        byte[]? Datagram,
        IPEndPoint? Remote,
        Action? Action);
}
