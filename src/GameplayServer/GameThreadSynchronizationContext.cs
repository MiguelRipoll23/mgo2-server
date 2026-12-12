using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The synchronization context of the game thread: every continuation posted to it
/// runs on that one thread, in the order it was posted.
/// </summary>
/// <remarks>
/// An <c>await</c> started on the game thread captures this context, so the code
/// after it comes back here rather than to the thread pool. A wait does not hold
/// the thread: while one coroutine waits out a delay, the others run.
/// </remarks>
/// <param name="logger">Logger a failed callback is reported to.</param>
public sealed class GameThreadSynchronizationContext(ILogger logger) : SynchronizationContext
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

    /// <summary>Runs posted callbacks on the calling thread until <see cref="Complete"/>.</summary>
    public void Run()
    {
        thread = Thread.CurrentThread;
        foreach (var (callback, state) in queue.GetConsumingEnumerable())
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
    }

    /// <summary>Stops taking callbacks; <see cref="Run"/> returns once the queue is empty.</summary>
    public void Complete() => queue.CompleteAdding();
}
