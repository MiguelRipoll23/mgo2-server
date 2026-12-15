using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The synchronization context of the game thread: every continuation posted to it
/// runs on that one thread, in the order it was posted, inside the room's fixed tick.
/// </summary>
/// <remarks>
/// <para>
/// An <c>await</c> started on the game thread captures this context, so the code
/// after it comes back here rather than to the thread pool. A wait does not hold
/// the thread: while one coroutine waits out a delay, the others run.
/// </para>
/// <para>
/// <b>The thread runs in ticks.</b> Each tick releases the waits that are due
/// (<see cref="GameTickService.Begin"/>), runs what is queued — what was posted
/// between two ticks and what that work posts in turn — and ends with the
/// end-of-tick work, the outbox flush (<see cref="GameTickService.End"/>). It then
/// sleeps until the next tick is due. A datagram that arrives mid-sleep is handled
/// at the start of the next tick, which is where the image's own frame reads its
/// socket (<c>receive_p2p_datagrams</c> first in <c>P2P_PhaseTick_SendOperations</c>).
/// </para>
/// <para>
/// A tick that runs past the start of the next one leaves what is still queued to
/// it, and a loop that falls more than a tick behind skips the ticks it missed
/// rather than running them back to back.
/// </para>
/// </remarks>
/// <param name="ticks">The tick clock the thread runs.</param>
/// <param name="logger">Logger a failed callback is reported to.</param>
public sealed class GameThreadSynchronizationContext(GameTickService ticks, ILogger logger) : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> queue = [];
    private Thread? thread;

    /// <summary>How many callbacks are waiting for the game thread.</summary>
    public int Pending => queue.Count;

    /// <inheritdoc />
    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            queue.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // The game thread has stopped. What is still in flight — a worker
            // winding down after the stop — finishes on the thread pool instead
            // of never running at all.
            ThreadPool.QueueUserWorkItem(_ => d(state));
        }
    }

    /// <inheritdoc />
    public override void Send(SendOrPostCallback d, object? state)
    {
        if (Thread.CurrentThread == thread)
        {
            d(state);
            return;
        }

        using var done = new ManualResetEventSlim();
        Exception? failure = null;
        Post(
            _ =>
            {
                try
                {
                    d(state);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                finally
                {
                    done.Set();
                }
            },
            null);
        done.Wait();
        if (failure is not null)
        {
            throw failure;
        }
    }

    /// <inheritdoc />
    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs ticks on the calling thread until <see cref="Complete"/> and the queue is empty.</summary>
    public void Run()
    {
        thread = Thread.CurrentThread;
        ticks.Bind();
        var tick = (long)Math.Floor(ticks.ElapsedMilliseconds / GameTickService.TickMilliseconds);
        while (true)
        {
            ticks.Begin(tick);
            var nextStart = GameTickService.StartOf(tick + 1);
            while (ticks.ElapsedMilliseconds < nextStart && queue.TryTake(out var item))
            {
                Invoke(item.Callback, item.State);
            }

            ticks.End();
            if (queue.IsCompleted)
            {
                // A wait still held when the room stops is never released: what was
                // waiting belongs to a room that is gone.
                return;
            }

            tick++;
            var wait = GameTickService.StartOf(tick) - ticks.ElapsedMilliseconds;
            if (wait > 0)
            {
                Thread.Sleep(TimeSpan.FromMilliseconds(wait));

                // A sleep can end a fraction of a millisecond early; a tick never
                // starts before its time, or a wait would resume short of its delay.
                while (ticks.ElapsedMilliseconds < GameTickService.StartOf(tick))
                {
                    Thread.Yield();
                }
            }
            else if (-wait >= GameTickService.TickMilliseconds)
            {
                var current = (long)Math.Floor(ticks.ElapsedMilliseconds / GameTickService.TickMilliseconds);
                logger.LogDebug(
                    "The game thread fell {Missed} tick(s) behind at tick {Tick}; skipping them",
                    current - tick,
                    tick);
                tick = current;
            }
        }
    }

    private void Invoke(SendOrPostCallback callback, object? state)
    {
        try
        {
            callback(state);
        }
        catch (Exception exception)
        {
            // An exception that escapes a callback is one an `async void` threw;
            // it is reported, and the thread keeps serving the room.
            logger.LogError(exception, "A callback on the game thread failed");
        }
    }

    /// <summary>Stops taking callbacks; <see cref="Run"/> returns once the queue is empty.</summary>
    public void Complete() => queue.CompleteAdding();
}
