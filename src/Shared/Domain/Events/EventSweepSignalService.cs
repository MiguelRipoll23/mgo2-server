namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Tells this process's event sweeps that there is new work for them: a team
/// entered a field, or a match was created.
/// <para>
/// The sweeps sleep on a slow cadence while nothing is in flight, so an idle
/// event lobby does not ask the database something every second. This signal is
/// what lets them sleep without making the first player wait: the change that
/// creates work wakes them at once. It is in-process only. Work another process
/// creates is picked up on the next idle run, and the sweeps keep their fast
/// cadence for as long as they see work in flight.
/// </para>
/// </summary>
public sealed class EventSweepSignalService
{
    private readonly Lock gate = new();
    private readonly List<Action> listeners = [];

    /// <summary>Registers a callback that is run on every signal.</summary>
    /// <param name="listener">Callback to run; it must return without blocking.</param>
    public void Subscribe(Action listener)
    {
        lock (gate)
        {
            listeners.Add(listener);
        }
    }

    /// <summary>Signals every listener that there is new event work.</summary>
    public void Raise()
    {
        Action[] snapshot;
        lock (gate)
        {
            snapshot = [.. listeners];
        }

        foreach (var listener in snapshot)
        {
            listener();
        }
    }
}
