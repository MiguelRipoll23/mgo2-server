namespace Mgo2Server.GameplayServer;

/// <summary>
/// A period counted on the room's tick clock: the tick loop's own
/// <see cref="PeriodicTimer"/>.
/// </summary>
/// <remarks>
/// <para>
/// The period is held against the clock the timer started on, so a slow tick does
/// not push the next one out, exactly as the periodic timer it replaces held it. The
/// beat's 33 ms falls on every second tick, and the half tick it is short of 33.3
/// is carried instead of rounded away.
/// </para>
/// <para>
/// <b>A late period is not paid twice.</b> When the loop falls behind, the periods
/// it missed are skipped, the next one starts on the next tick, and the period after
/// it is counted from there: two beats never go out in one tick's flush, nor in two
/// ticks back to back to make up for the delay.
/// </para>
/// </remarks>
public sealed class GameTickTimer : IDisposable
{
    private readonly GameTickService ticks;
    private readonly double periodMilliseconds;
    private double nextMilliseconds;
    private bool disposed;

    /// <summary>Starts a period on the tick clock, its first tick one period away.</summary>
    /// <param name="ticks">The room's ticks.</param>
    /// <param name="periodMilliseconds">The period, longer than zero.</param>
    internal GameTickTimer(GameTickService ticks, double periodMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(periodMilliseconds);
        this.ticks = ticks;
        this.periodMilliseconds = periodMilliseconds;
        nextMilliseconds = ticks.ElapsedMilliseconds + periodMilliseconds;
    }

    /// <summary>Waits for the period's next tick.</summary>
    /// <param name="cancellationToken">Token that cancels the wait.</param>
    /// <returns><c>true</c> at the tick; <c>false</c> once the timer has been disposed.</returns>
    public async ValueTask<bool> WaitForNextTickAsync(CancellationToken cancellationToken = default)
    {
        if (disposed)
        {
            return false;
        }

        if (!ticks.IsGameThread)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(periodMilliseconds), cancellationToken);
            return !disposed;
        }

        var due = ticks.TickAt(nextMilliseconds);
        var onTime = GameTickService.StartOf(due - 1) < nextMilliseconds;
        nextMilliseconds = onTime
            ? nextMilliseconds + periodMilliseconds
            : GameTickService.StartOf(due) + periodMilliseconds - GameTickService.TickMilliseconds / 2;
        var reached = await ticks.WaitForTick(due, cancellationToken);
        return reached && !disposed;
    }

    /// <inheritdoc />
    public void Dispose() => disposed = true;
}
