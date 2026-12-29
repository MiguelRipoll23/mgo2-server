using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Who gives whom the wake-up call, from the wakers' own position records.
/// </summary>
/// <remarks>
/// <para>
/// Kneeling down (motion <c>0x50</c>) wakes nobody by itself: it takes the wake-up call that
/// follows, motion <c>0x51</c>, which the client plays with its voice line.
/// </para>
/// <para>
/// <c>PlayerAwake_WakeOrSearchState</c> (ELF <c>0x878DE0</c>) counts the time its motion
/// <c>0x51</c> has played. From a third of a second on, each frame gives the body it names
/// stamina while that body is stunned or asleep, and the first frame that finds it up is one
/// wake. The motion that follows, <c>0x52</c>, still takes a wake for a quarter of a second
/// (<c>0x8785A8</c>). Its record names nobody, unlike the ones before it.
/// </para>
/// <para>
/// The stamina goes to an enemy who is searched as well: the image asks about sides only for
/// the counter (<see cref="RuleEngineService"/>).
/// </para>
/// </remarks>
public sealed class WakeService
{
    /// <summary>How long the motion plays before it does anything: 100 ticks of 300 a second.</summary>
    private const int EffectMilliseconds = 333;

    /// <summary>How long getting up again still takes a wake: 75 ticks.</summary>
    private const int RisingMilliseconds = 250;

    /// <summary>How long a motion stands without another record of it.</summary>
    private const int SilenceMilliseconds = 1_000;

    /// <summary>Offset of the slot a partner motion names, behind the ordinary record.</summary>
    private const int PartnerOffset = PlayerPosition.BodyLength;

    private readonly Lock gate = new();
    private readonly Dictionary<byte, Wake> wakes = [];

    /// <summary>Reads one position record of a player; any motion but the waking ones ends its wake.</summary>
    /// <param name="waker">Slot of the player that wrote it.</param>
    /// <param name="body">The record's body.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void Note(byte waker, ReadOnlySpan<byte> body, long now)
    {
        if (ActorPoseUtils.Decode(body) is not { } pose)
        {
            return;
        }

        var partner = body.Length > PartnerOffset ? body[PartnerOffset] : (byte?)null;
        lock (gate)
        {
            wakes.TryGetValue(waker, out var held);
            var standing = held is not null && now - held.SeenAt <= SilenceMilliseconds ? held : null;
            switch (pose.Motion)
            {
                case ActorMotion.WakeUpCall when partner is { } woken:
                    wakes[waker] = standing is { RisingAt: null } && standing.Woken == woken
                        ? standing with { SeenAt = now }
                        : new Wake(woken, now, now);
                    break;
                case ActorMotion.WakeTeamMateEnd when standing is not null:
                    wakes[waker] = standing with { SeenAt = now, RisingAt = standing.RisingAt ?? now };
                    break;
                default:
                    wakes.Remove(waker);
                    break;
            }
        }
    }

    /// <summary>The players giving a downed body stamina. Each of them adds its own.</summary>
    /// <param name="woken">Slot of the body.</param>
    /// <param name="now">The time, in milliseconds.</param>
    /// <returns>The wakers' slots.</returns>
    public IReadOnlyList<byte> WakersOf(byte woken, long now)
    {
        lock (gate)
        {
            return
            [
                .. wakes
                    .Where(entry => entry.Value.Woken == woken
                        && entry.Value.RisingAt is null
                        && now - entry.Value.SeenAt <= SilenceMilliseconds
                        && now - entry.Value.StartedAt >= EffectMilliseconds)
                    .Select(entry => entry.Key),
            ];
        }
    }

    /// <summary>Takes the wakes that have just succeeded, each of them once.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The time, in milliseconds.</param>
    /// <returns>Each waker with the player it woke.</returns>
    public IReadOnlyList<(byte Waker, byte Woken)> Take(IReadOnlyList<RuleParticipant> players, long now)
    {
        ArgumentNullException.ThrowIfNull(players);

        lock (gate)
        {
            List<(byte Waker, byte Woken)> taken = [];
            foreach (var (waker, wake) in wakes.ToList())
            {
                if (wake.IsCounted
                    || now - wake.SeenAt > SilenceMilliseconds
                    || (wake.RisingAt ?? now) - wake.StartedAt < EffectMilliseconds
                    || now - (wake.RisingAt ?? now) > RisingMilliseconds
                    || !players.Any(player => player.Slot == wake.Woken && player.CanFight))
                {
                    continue;
                }

                wakes[waker] = wake with { IsCounted = true };
                taken.Add((waker, wake.Woken));
            }

            return taken;
        }
    }

    /// <summary>Forgets everything, because a round opens or the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            wakes.Clear();
        }
    }

    /// <summary>One player waking another.</summary>
    /// <param name="Woken">Slot of the body.</param>
    /// <param name="StartedAt">When the waking motion began.</param>
    /// <param name="SeenAt">When a record last carried it.</param>
    private sealed record Wake(byte Woken, long StartedAt, long SeenAt)
    {
        /// <summary>When the waker began to get up, or <c>null</c> while it still wakes.</summary>
        public long? RisingAt { get; init; }

        /// <summary>Whether the wake was taken already.</summary>
        public bool IsCounted { get; init; }
    }
}
