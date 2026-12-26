using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The bots' traps as devices of the round. A bot has no client to ask for one, so its side
/// of the exchange is this host's.
/// </summary>
public sealed partial class RuleEngineService
{
    /// <summary>Sets a bot's trap down; its records ride the next beat.</summary>
    /// <param name="slot">The bot's slot.</param>
    /// <param name="item">The trap.</param>
    /// <param name="at">Where it lies.</param>
    /// <returns>The trap's object id, or null when no round is open.</returns>
    public async Task<ushort?> SetDownTrapAsync(byte slot, WorldObjectItem item, RuleStagePoint at)
    {
        await tickGate.WaitAsync();
        try
        {
            if (!roundState.IsOpen)
            {
                return null;
            }

            var (objectId, records) = devices.SetDownTrap(slot, item, at);
            pendingModeRecords.AddRange(records);
            return objectId;
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>The devices still lying in the round: a client may have taken one away.</summary>
    /// <returns>Their object ids.</returns>
    public async Task<IReadOnlySet<ushort>> LyingDevicesAsync()
    {
        await tickGate.WaitAsync();
        try
        {
            return devices.Lying();
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>Ends a bot's trap; its records ride the next beat.</summary>
    /// <param name="objectId">The trap.</param>
    /// <param name="reason">Why it ended.</param>
    /// <returns>A task that ends once the trap is gone.</returns>
    public async Task EndTrapAsync(ushort objectId, WorldObjectRemovalReason reason)
    {
        await tickGate.WaitAsync();
        try
        {
            pendingModeRecords.AddRange(devices.RemoveTrap(objectId, reason));
        }
        finally
        {
            tickGate.Release();
        }
    }
}
