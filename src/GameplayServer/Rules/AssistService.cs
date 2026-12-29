namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Who earns an assist when an enemy is killed or knocked out by somebody else.
/// </summary>
/// <remarks>
/// <para>
/// <c>Supervisor_CreditKillAssists</c> (ELF <c>0x75D6A0</c>) looks at two players: the one
/// whose knock-out the victim is still in (<c>0x75D660</c>), and the one who has the victim in
/// a CQC hold (<c>Match_NoteHoldScoreEvent</c>, <c>0x74BAA8</c>). Each earns one unless it is
/// the attacker itself. Its per-frame pass (<c>0x75D860</c>) forgets a knock-out the victim has
/// recovered from and a hold that was let go.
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

    /// <summary>How long a hold stands without another of the holder's records restating it.</summary>
    private const int HoldMilliseconds = 1_000;

    private readonly Lock gate = new();
    private readonly Dictionary<byte, (byte Attacker, long At)> knockouts = [];
    private readonly Dictionary<byte, (byte Holder, long At)> holds = [];

    /// <summary>A player knocked an enemy out.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void NoteKnockout(byte attacker, byte victim, long now)
    {
        lock (gate)
        {
            knockouts[victim] = (attacker, now);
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

    /// <summary>The enemy whose knock-out a player is in, or has only just recovered from.</summary>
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
            if (knockouts.TryGetValue(victim, out var knockout) && knockout.Attacker != attacker)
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

    /// <summary>Forgets the knock-outs the victims have recovered from.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void Advance(IReadOnlyList<RuleParticipant> players, long now)
    {
        ArgumentNullException.ThrowIfNull(players);

        lock (gate)
        {
            // A dead victim keeps its knock-out: its kill may still be on its way here.
            foreach (var player in players.Where(player => player.Alive && !player.KnockedOut))
            {
                if (knockouts.TryGetValue(player.Slot, out var knockout) && now - knockout.At > PoseDelayMilliseconds)
                {
                    knockouts.Remove(player.Slot);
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
}
