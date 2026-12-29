using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// What a kill or a knock-out earns beside the score: Drebin points and streaks.
/// </summary>
/// <remarks>Split from <c>RuleEngineService.Modes.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>
    /// The scores as the last beat left them: the image ranks a victim before the blow
    /// changes anybody's score.
    /// </summary>
    private IReadOnlyDictionary<byte, int> standings = new Dictionary<byte, int>();

    /// <summary>
    /// A player knocked another out, which ends the victim's streaks and which a Drebin
    /// Points round pays for.
    /// </summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="headshot">Whether the blow hit the head.</param>
    public void NoteKnockout(byte attacker, byte victim, bool headshot = false)
    {
        AwardPoints(attacker, victim, headshot, knockout: true);
        NoteStreaks(attacker, victim, headshot, knockout: true);
    }

    private void NoteStreaks(byte attacker, byte victim, bool headshot, bool knockout)
    {
        if (roundState.IsOpen)
        {
            streaks.NoteDefeat(attacker, victim, headshot, knockout, attacker != victim && !AreEnemies(attacker, victim));
        }
    }

    private void AwardPoints(byte attacker, byte victim, bool headshot, bool knockout)
    {
        if (!roundState.IsOpen || !IsDrebinRound || !AreEnemies(attacker, victim))
        {
            return;
        }

        // Supervisor_HostScoreKill (ELF 0x74CF80) scores no body kill of a Headshots Only
        // round; a knock-out counts wherever it lands.
        if (!knockout && !headshot && (matchSettings.CurrentRoundOptions & RoundOption.HeadshotsOnly) != 0)
        {
            return;
        }

        drebinPoints.NoteDefeat(attacker, rule, RankOf(victim), headshot, knockout);
    }

    /// <summary>A player's place on its side by score, or among everyone when it has no side.</summary>
    /// <remarks>
    /// Equal scores share the better place, so everyone leads while nobody has scored
    /// (the image's ranking pass, ELF <c>0xBDEF58</c>).
    /// </remarks>
    private int RankOf(byte slot)
    {
        var own = standings.GetValueOrDefault(slot);
        var team = TeamOf(slot);
        return 1 + sides.Count(side =>
            side.Key != slot
            && (team is not (0 or 1) || side.Value == team)
            && standings.GetValueOrDefault(side.Key) > own);
    }
}
