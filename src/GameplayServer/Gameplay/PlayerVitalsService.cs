using Mgo2Server.Shared.Domain.Characters;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// Holds the health and stamina each player last reported, keyed by the player's
/// character id: a player writes from more than one endpoint, and the roster files
/// it under another, so the character is the key every reader and writer shares.
/// </summary>
/// <remarks>
/// <para>
/// <b>This is the one place a player's vitals are read, and a hit the bots land is
/// the one value written back.</b> A client reports its own health and stamina under
/// <c>0x0080</c> (and <c>0x0880</c> for the second player's record), which
/// <c>UDP_GAME_CAPTURE.md</c> §5 measures end to end — 250 is full, 0 is death,
/// and the ladder between them is the game's own — and those records reach this
/// host already. What they were not was *kept*: a tick record with no handler of
/// its own is relayed to the room's other peers and forgotten, so the host could
/// not say what any player's health was.
/// </para>
/// <para>
/// <b>The beat's constant <c>fa fa</c> is kept until this host has a hit of its
/// own to state.</b> The steady stream's two-byte vitals record is <c>fa fa</c> in
/// all 4 298 captured observations, including while <c>0x0080</c> reports death
/// (<see cref="MatchRecords.MatchRecordBodiesUtils.Vitals"/>), and that is what
/// this host writes while <see cref="NoteDamage"/> has set nothing. Once it has,
/// the beat carries the health the hit left: this room's beat writes that record
/// under the player's own actor identifier (<see cref="MatchRecords.MatchRecordService"/>),
/// where a constant full health is a bar that never moves, which is the report of
/// 2026-11-11 — bots that aim, hit nothing visible, and a player who never falls.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class PlayerVitalsService(ILogger<PlayerVitalsService> logger)
{
    private readonly Dictionary<int, PlayerVitals> lastReported = [];

    /// <summary>
    /// Players whose health this host has set itself, with a hit it landed. A
    /// report from such a player does not raise the value again: the client does
    /// not know about the hit yet, and its own <c>fa fa</c> would put the bar back
    /// to full on the next tick — the room of 2026-11-11, whose player never fell.
    /// </summary>
    private readonly HashSet<int> held = [];

    /// <summary>Stamina of the players whose bar this host has spent.</summary>
    private readonly Dictionary<int, short> heldStamina = [];

    /// <summary>
    /// Records a player's vitals, and reports whether that is news.
    /// </summary>
    /// <remarks>
    /// Vitals arrive on the game's own tick — thousands of records a round — so
    /// only a change is news and only a change is logged at information. The
    /// first report of a player is news as well, because it is the point from
    /// which the host knows anything at all about the player's health.
    /// </remarks>
    /// <param name="characterId">Character of the player that reported them.</param>
    /// <param name="vitals">Health and stamina the report carried.</param>
    /// <returns><c>true</c> when the value differs from the one held.</returns>
    public bool Note(int characterId, PlayerVitals vitals)
    {
        ArgumentNullException.ThrowIfNull(vitals);

        if (held.Contains(characterId))
        {
            return false;
        }

        if (lastReported.TryGetValue(characterId, out var existing))
        {
            if (existing == vitals)
            {
                return false;
            }

            lastReported[characterId] = vitals;
            logger.LogInformation(
                "Character {CharacterId} is now at {Health} health and {Stamina} stamina, from {PreviousHealth}/{PreviousStamina}",
                characterId,
                vitals.Health,
                vitals.Stamina,
                existing.Health,
                existing.Stamina);
            return true;
        }

        lastReported[characterId] = vitals;
        logger.LogInformation(
            "Character {CharacterId} first reported {Health} health and {Stamina} stamina",
            characterId,
            vitals.Health,
            vitals.Stamina);
        return true;
    }

    /// <summary>
    /// Lowers a player's held health to what a hit this host landed leaves, and
    /// holds it against the client's own reports until the respawn clears it.
    /// </summary>
    /// <remarks>
    /// The beat's vitals record rides the player's own actor identifier in this
    /// room (<see cref="MatchRecords.MatchRecordService"/>), so a constant
    /// <c>fa fa</c> written there every 33 ms is a health bar that never moves. The
    /// value held here is what that record carries while a hit stands.
    /// </remarks>
    /// <param name="characterId">Character of the player that was hit.</param>
    /// <param name="vitals">Health the hit leaves.</param>
    public void NoteDamage(int characterId, PlayerVitals vitals)
    {
        ArgumentNullException.ThrowIfNull(vitals);

        if (lastReported.TryGetValue(characterId, out var existing)
            && existing.Health <= vitals.Health)
        {
            return;
        }

        lastReported[characterId] = vitals;
        held.Add(characterId);
    }

    /// <summary>
    /// Raises a player's held health as it fills by itself (<see cref="HealthRefill"/>).
    /// </summary>
    /// <param name="characterId">Character of the player.</param>
    /// <param name="health">The health; a full bar gives the value back to the player's own reports.</param>
    public void NoteHealthRefill(int characterId, short health)
    {
        lastReported[characterId] = PlayerVitals.Full with { Health = health };
        if (health >= PlayerVitals.MaximumValue)
        {
            held.Remove(characterId);
        }
    }

    /// <summary>
    /// Keeps the stamina this host has left a player, which the player's own reports do not
    /// change: the host is the one that counts it.
    /// </summary>
    /// <param name="characterId">Character of the player.</param>
    /// <param name="stamina">The stamina; a full bar drops the value.</param>
    public void NoteStamina(int characterId, short stamina)
    {
        if (stamina >= PlayerVitals.MaximumValue)
        {
            heldStamina.Remove(characterId);
            return;
        }

        heldStamina[characterId] = stamina;
    }

    /// <summary>
    /// Clears a held hit, because the player has stood up again at full health.
    /// </summary>
    /// <param name="characterId">Character of the player that respawned.</param>
    public void Restore(int characterId)
    {
        held.Remove(characterId);
        heldStamina.Remove(characterId);
        lastReported[characterId] = PlayerVitals.Full;
    }

    /// <summary>
    /// Puts every player back at full health for a round that is opening.
    /// </summary>
    /// <remarks>
    /// <b>A round begins with everyone alive, and a hit is not the round's.</b>
    /// A hit this host landed is held against the client's own reports until the
    /// respawn clears it (<see cref="NoteDamage"/>), and the round boundary is
    /// that respawn: left held, the beat writes the dead value under the next
    /// round's actor identifier and the character does not come back. A player
    /// who is dead when the round ends is alive in the next one, so the value a
    /// round opens with is full for every player the host was holding.
    /// </remarks>
    public void BeginRound()
    {
        foreach (var character in held)
        {
            lastReported[character] = PlayerVitals.Full;
        }

        held.Clear();
        heldStamina.Clear();
    }

    /// <summary>
    /// The vitals a player last reported.
    /// </summary>
    /// <param name="characterId">Character of the player.</param>
    /// <param name="vitals">The value held, when there is one.</param>
    /// <returns><c>true</c> when the player has reported vitals, or this host has spent its stamina.</returns>
    public bool TryGet(int characterId, out PlayerVitals vitals)
    {
        var isKnown = lastReported.TryGetValue(characterId, out vitals!);
        if (!heldStamina.TryGetValue(characterId, out var stamina))
        {
            return isKnown;
        }

        vitals = (vitals ?? PlayerVitals.Full) with { Stamina = stamina };
        return true;
    }

    /// <summary>Drops every player's vitals, because the room has emptied.</summary>
    public void Reset()
    {
        lastReported.Clear();
        held.Clear();
        heldStamina.Clear();
    }

    /// <summary>
    /// Drops a player's vitals, because the player has left the room. Called by
    /// the session reaper.
    /// </summary>
    /// <param name="characterId">Character of the player that left.</param>
    /// <returns><c>true</c> when the player had reported a value.</returns>
    public bool Forget(int characterId)
    {
        held.Remove(characterId);
        heldStamina.Remove(characterId);
        if (!lastReported.Remove(characterId))
        {
            return false;
        }

        logger.LogDebug(
            "Character {CharacterId} left with vitals held; {PlayerCount} player(s) still have a value",
            characterId,
            lastReported.Count);
        return true;
    }
}
