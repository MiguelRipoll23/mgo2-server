namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Who earns an assist when an enemy is killed or knocked out by somebody else.
/// </summary>
/// <remarks>
/// <para>
/// <c>Supervisor_CreditKillAssists</c> (ELF <c>0x75D6A0</c>) looks at two players: the one
/// whose knock-out the victim is still in (<c>0x75D660</c>), and the one who has the victim in
/// a CQC hold (<c>Match_NoteHoldScoreEvent</c>, <c>0x74BAA8</c>). Each earns one unless it is
/// the attacker itself.
/// </para>
/// <para>
/// Its per-frame pass (<c>Assist_Tick</c>, <c>0x75D860</c>) forgets a hold as soon as it is let
/// go. A knock-out pays nothing while its victim is up, but is remembered for 15 s: a victim
/// knocked over in that time (<see cref="RuleParticipant.IsDown"/>) is worth an assist again,
/// and the team mate who woke it is credited for the enemy's knock-out.
/// </para>
/// <para>
/// An assist for a hacked SOP is the clients' to report (<c>24 &lt;slot&gt;</c>).
/// </para>
/// </remarks>
public sealed class AssistService
{
    /// <summary>
    /// How long a knock-out stands without the victim's own pose showing it: the time its
    /// client takes to report the fall.
    /// </summary>
    private const int PoseDelayMilliseconds = 1_000;

    /// <summary>How long a knock-out is remembered once its victim is up: 4500 ticks.</summary>
    private const int MemoryMilliseconds = 15_000;

    /// <summary>How long a hold stands without another of the holder's records restating it.</summary>
    private const int HoldMilliseconds = 1_000;

    private readonly Lock gate = new();
    private readonly Dictionary<byte, Knockout> knockouts = [];
    private readonly Dictionary<byte, (byte Holder, long At)> holds = [];

    /// <summary>A player knocked an enemy out.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void NoteKnockout(byte attacker, byte victim, long now)
    {
        lock (gate)
        {
            knockouts[victim] = new Knockout(attacker, now, now);
        }
    }

    /// <summary>A player has an enemy in a hold.</summary>
    /// <param name="holder">The holder's slot.</param>
    /// <param name="held">The held player's slot.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void NoteHold(byte holder, byte held, long now)
    {
        lock (gate)
        {
            holds[held] = (holder, now);
        }
    }

    /// <summary>A player let go of whom it held.</summary>
    /// <param name="holder">The holder's slot.</param>
    public void ReleaseHolds(byte holder)
    {
        lock (gate)
        {
            foreach (var held in holds.Where(entry => entry.Value.Holder == holder).Select(entry => entry.Key).ToList())
            {
                holds.Remove(held);
            }
        }
    }

    /// <summary>The enemy whose knock-out a player is in, or got up from in the last 15 s.</summary>
    /// <param name="victim">The player's slot.</param>
    /// <returns>The enemy's slot, or <c>null</c>.</returns>
    public byte? AttackerOf(byte victim)
    {
        lock (gate)
        {
            return knockouts.TryGetValue(victim, out var knockout) ? knockout.Attacker : null;
        }
    }

    /// <summary>Takes the assists a defeat pays.</summary>
    /// <param name="attacker">Slot of the player who killed or knocked the victim out.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="now">The time, in milliseconds.</param>
    /// <returns>The slots that earn one each.</returns>
    public IReadOnlyList<byte> Take(byte attacker, byte victim, long now)
    {
        lock (gate)
        {
            List<byte> earned = [];
            if (knockouts.TryGetValue(victim, out var knockout)
                && !knockout.IsUp
                && knockout.Attacker != attacker)
            {
                knockouts.Remove(victim);
                earned.Add(knockout.Attacker);
            }

            if (holds.TryGetValue(victim, out var hold)
                && hold.Holder != attacker
                && now - hold.At <= HoldMilliseconds)
            {
                holds.Remove(victim);
                earned.Add(hold.Holder);
            }

            return earned;
        }
    }

    /// <summary>Follows which victims are up, and forgets the knock-outs and holds that are over.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void Advance(IReadOnlyList<RuleParticipant> players, long now)
    {
        ArgumentNullException.ThrowIfNull(players);

        lock (gate)
        {
            foreach (var player in players)
            {
                if (holds.Count > 0 && (!player.Alive || player.IsDown))
                {
                    ReleaseHolds(player.Slot);
                }

                if (!knockouts.TryGetValue(player.Slot, out var knockout))
                {
                    continue;
                }

                if (player.Alive && player.IsDown)
                {
                    knockouts[player.Slot] = knockout with { DownAt = now, IsUp = false };
                }
                else if (now - knockout.DownAt > MemoryMilliseconds)
                {
                    knockouts.Remove(player.Slot);
                }
                else if (player.Alive && now - knockout.At > PoseDelayMilliseconds)
                {
                    // Not when it is dead: the kill may still be on its way here.
                    knockouts[player.Slot] = knockout with { IsUp = true };
                }
            }
        }
    }

    /// <summary>Forgets everything, because a round opens or the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            knockouts.Clear();
            holds.Clear();
        }
    }

    /// <summary>One player's last knock-out.</summary>
    /// <param name="Attacker">Slot of the enemy who dealt it.</param>
    /// <param name="At">When it was dealt.</param>
    /// <param name="DownAt">When the victim was last seen down.</param>
    private sealed record Knockout(byte Attacker, long At, long DownAt)
    {
        /// <summary>Whether the victim has got up, which stops it paying an assist.</summary>
        public bool IsUp { get; init; }
    }
}
