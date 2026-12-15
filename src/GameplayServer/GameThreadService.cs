using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// Runs the gameplay server on one dedicated game thread.
/// </summary>
/// <remarks>
/// <para>
/// <b>One writer for the room.</b> A professional game server keeps its simulation on
/// one thread and lets everything else talk to it. This host's room is driven by many
/// coroutines — a datagram's handler, each peer's beat and runs, the bots' publishers,
/// the population and match workers, the session reaper and the coordination stream
/// with the HTTP API. Started here, every one of them continues on the game thread
/// (<see cref="GameThreadSynchronizationContext"/>): they still interleave at their
/// awaits, with the timing each already keeps, but never two at the same instant.
/// </para>
/// <para>
/// <b>So room state takes no lock.</b> A synchronous stretch of code between two
/// awaits runs to its end before anything else touches the room. What still needs
/// guarding is a sequence that spans an await, and that is what the room's few
/// <see cref="SemaphoreSlim"/> gates are for. Code that touches room state must
/// therefore never leave the game thread: no <c>Task.Run</c>, no
/// <c>ConfigureAwait(false)</c>, no <see cref="System.Threading.Timer"/> callback;
/// a periodic job is a <see cref="PeriodicTimer"/> awaited here.
/// </para>
/// <para>
/// The datagrams keep their own order on top of that: the gameplay loop handles one
/// at a time and waits for it, as before (<see cref="GameplayLoopService"/>).
/// </para>
/// </remarks>
/// <param name="logger">Logger of the host.</param>
public sealed class GameThreadService(ILogger logger)
{
    /// <summary>
    /// Runs a call on a new game thread and serves that thread until the call's task
    /// ends.
    /// </summary>
    /// <param name="entry">The call to run, whose continuations stay on the thread.</param>
    /// <returns>A task that ends as the call's task does.</returns>
    public Task RunAsync(Func<Task> entry)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => Serve(entry, completion))
        {
            IsBackground = true,
            Name = "gameplay",
        };
        thread.Start();
        return completion.Task;
    }

    private void Serve(Func<Task> entry, TaskCompletionSource completion)
    {
        var context = new GameThreadSynchronizationContext(logger);
        SynchronizationContext.SetSynchronizationContext(context);
        logger.LogInformation("The room runs on one game thread");

        Task running;
        try
        {
            running = entry();
        }
        catch (Exception exception)
        {
            running = Task.FromException(exception);
        }

        running.ContinueWith(_ => context.Complete(), TaskScheduler.Default);
        context.Run();

        if (running.IsFaulted)
        {
            completion.SetException(running.Exception!.InnerExceptions);
        }
        else if (running.IsCanceled)
        {
            completion.SetCanceled();
        }
        else
        {
            completion.SetResult();
        }
    }
}
