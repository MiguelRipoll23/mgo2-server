using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The room's fixed tick: the clock every wait of the room is counted on, and the
/// end-of-tick work that flushes what the tick wrote.
/// </summary>
/// <remarks>
/// <para>
/// <b>One tick is one frame of the image's own loop.</b> The client's per-frame tick
/// (<c>P2P_PhaseTick_SendOperations</c>, <c>0x2729d8</c>) receives first, then runs the
/// phase's records, and the records it sends are appended to the peer's datagram buffer
/// (<c>append_udp_datagram_to_send_buffer</c>, <c>0x2696d8</c>) rather than each written
/// on its own. The game thread does the same: it releases the waits that are due, runs
/// what is queued (the datagrams that arrived among it), and then flushes each
/// session's outbox once.
/// </para>
/// <para>
/// <b>Sixty ticks a second.</b> The beat the captures measure is 30.3 frames a second
/// (<see cref="MatchRecords.MatchRecordFramesUtils.FramePeriodMilliseconds"/>), two
/// ticks here, and the shortest repeat the host writes, a downed actor's vitals at
/// 17 ms, is one.
/// </para>
/// <para>
/// <b>A wait is due at a tick, not at a timer's whim.</b> <see cref="DelayAsync"/> and
/// <see cref="CreateTimer"/> name the first tick that starts at or after the instant they
/// ask for, on one clock that starts with the loop. Nothing waits on a thread-pool
/// timer, so two waits that are due together resume in the same tick, in the order
/// they were made, and a period never lands two beats in one tick.
/// </para>
/// <para>
/// Every member but <see cref="ElapsedMilliseconds"/> belongs to the game thread. A wait
/// asked for from any other thread falls back to <see cref="Task.Delay(int, CancellationToken)"/>,
/// whose continuation still returns to the game thread through its context.
/// </para>
/// </remarks>
/// <param name="logger">Logger an end-of-tick failure is reported to.</param>
public sealed class GameTickService(ILogger<GameTickService> logger)
{
    /// <summary>How many ticks the room runs a second.</summary>
    public const int TicksPerSecond = 60;

    /// <summary>The length of one tick.</summary>
    public const double TickMilliseconds = 1000.0 / TicksPerSecond;

    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly PriorityQueue<TickWait, (long Tick, long Order)> waits = new();
    private readonly List<Action> endOfTick = [];
    private long order;
    private Thread? gameThread;

    /// <summary>The tick being run, counted from the loop's start.</summary>
    public long CurrentTick { get; private set; }

    /// <summary>Milliseconds on the tick clock since the loop started.</summary>
    public double ElapsedMilliseconds => clock.Elapsed.TotalMilliseconds;

    /// <summary>The instant on the tick clock that a tick is due to start at.</summary>
    /// <param name="tick">Tick to place.</param>
    public static double StartOf(long tick) => tick * TickMilliseconds;

    /// <summary>
    /// The first tick that starts at or after an instant on the tick clock, and never
    /// the tick being run: a wait always resumes in a later tick.
    /// </summary>
    /// <param name="instantMilliseconds">Instant on the tick clock.</param>
    public long TickAt(double instantMilliseconds) =>
        Math.Max(CurrentTick + 1, (long)Math.Ceiling(instantMilliseconds / TickMilliseconds - 1e-9));

    /// <summary>Adds work that runs at the end of every tick, after what was queued.</summary>
    /// <param name="action">Work to run, on the game thread.</param>
    public void OnTickEnd(Action action) => endOfTick.Add(action);

    /// <summary>
    /// Completes at the first tick that starts once the given time has passed.
    /// </summary>
    /// <param name="milliseconds">How long to wait; zero or less completes at once.</param>
    /// <param name="cancellationToken">Token that cancels the wait.</param>
    public Task DelayAsync(int milliseconds, CancellationToken cancellationToken = default)
    {
        if (milliseconds <= 0)
        {
            return cancellationToken.IsCancellationRequested
                ? Task.FromCanceled(cancellationToken)
                : Task.CompletedTask;
        }

        if (!IsGameThread)
        {
            return Task.Delay(milliseconds, cancellationToken);
        }

        return WaitForTick(TickAt(ElapsedMilliseconds + milliseconds), cancellationToken);
    }

    /// <summary>
    /// Completes at the first tick that starts once the given time has passed.
    /// </summary>
    /// <param name="delay">How long to wait; zero or less completes at once.</param>
    /// <param name="cancellationToken">Token that cancels the wait.</param>
    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) =>
        DelayAsync((int)Math.Ceiling(Math.Min(delay.TotalMilliseconds, int.MaxValue)), cancellationToken);

    /// <summary>Creates a period counted in ticks, the tick loop's own periodic timer.</summary>
    /// <param name="periodMilliseconds">The period.</param>
    public GameTickTimer CreateTimer(double periodMilliseconds) => new(this, periodMilliseconds);

    /// <summary>Creates a period counted in ticks, the tick loop's own periodic timer.</summary>
    /// <param name="period">The period.</param>
    public GameTickTimer CreateTimer(TimeSpan period) => new(this, period.TotalMilliseconds);

    /// <summary>Whether the calling thread is the one the ticks run on.</summary>
    internal bool IsGameThread => gameThread is null || Thread.CurrentThread == gameThread;

    /// <summary>Completes when the given tick starts.</summary>
    /// <param name="tick">Tick to wait for.</param>
    /// <param name="cancellationToken">Token that cancels the wait.</param>
    internal Task<bool> WaitForTick(long tick, CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken))
            : default;
        waits.Enqueue(new TickWait(completion, registration), (tick, order++));
        return completion.Task;
    }

    /// <summary>Binds the ticks to the thread that runs them.</summary>
    internal void Bind() => gameThread = Thread.CurrentThread;

    /// <summary>Starts a tick: releases every wait due at or before it.</summary>
    /// <param name="tick">The tick that starts.</param>
    internal void Begin(long tick)
    {
        CurrentTick = tick;
        while (waits.TryPeek(out _, out var due) && due.Tick <= tick)
        {
            var wait = waits.Dequeue();
            wait.Registration.Dispose();
            wait.Completion.TrySetResult(true);
        }
    }

    /// <summary>Ends a tick: runs the end-of-tick work, the outbox flush among it.</summary>
    internal void End()
    {
        foreach (var action in endOfTick)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "End-of-tick work failed on tick {Tick}", CurrentTick);
            }
        }
    }

    private readonly record struct TickWait(TaskCompletionSource<bool> Completion, CancellationTokenRegistration Registration);
}
