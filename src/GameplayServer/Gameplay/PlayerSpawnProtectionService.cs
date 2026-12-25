using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// Knows which players are still protected after coming into play, which is when no
/// blow may touch them and the client draws them transparent.
/// </summary>
/// <remarks>
/// <para>
/// <b>The protection is the game's own, and the host is who enforces it.</b> Every
/// client counts it down for every player (<c>PlayerHealth_Tick</c>, <c>0x829390</c>,
/// and <c>PlayerHealth_TickTimers</c>, <c>0x823128</c>), and the hosting client
/// refuses a blow on a protected player in <c>Player_ReadDamageRecord</c>
/// (<c>0x810800</c>) before it applies or echoes it.
/// </para>
/// <para>
/// <b>It is held full while the player is not in play and runs once it is.</b> The
/// timer is set to <c>0x5DC</c> ticks of a 300 Hz clock while the life state is zero
/// (<c>Player_ApplyLifeState</c>, <c>0x8158C8</c>), so the five seconds start on the
/// first position record that reports the player alive.
/// </para>
/// <para>
/// <b>A player its own client still reports dead is out of reach as well.</b> This
/// host gives a dead player its health back on its own clock, which can run ahead of
/// the client's respawn; a blow in that gap would kill the player before it stood up.
/// </para>
/// <para>
/// <b>An attack ends it.</b> The timers clear it on the actions of the mask at
/// <c>0x11C7110</c> and on the motions <c>0x823128</c> compares by hand.
/// </para>
/// <para>
/// <b>A bot is a player like any other here.</b> The timer belongs to the actor and not
/// to who plays it, so a bot's is followed through the records this host writes for it,
/// which are the ones every client counts it down from.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class PlayerSpawnProtectionService(ILogger<PlayerSpawnProtectionService> logger)
{
    /// <summary>How long a player stays protected once in play: <c>0x5DC</c> ticks at 300 a second.</summary>
    public const int ProtectionMilliseconds = 5_000;

    /// <summary>The end of a protection that has not started to run.</summary>
    private const long NotRunning = long.MaxValue;

    /// <summary>
    /// The state record's actions that end the protection, one bit each: the client's
    /// own mask, which holds <c>0x01</c>–<c>0x03</c> (raising a weapon), <c>0x14</c> (a grenade
    /// readied), <c>0x17</c> (a CQC hold), <c>0x1B</c>, <c>0x1D</c>, <c>0x2D</c>,
    /// <c>0x34</c> and <c>0x39</c>.
    /// </summary>
    private const ulong EndingActions = 0x0210_2000_2890_000E;

    /// <summary>
    /// The motions that end it: the forward roll, setting a device down, CQC reaches
    /// and the weapon's butt, with the later additions to the same plug-ins.
    /// </summary>
    private static readonly HashSet<int> EndingMotions =
        [0x013, 0x045, 0x046, 0x04B, 0x0F9, 0x11B, 0x133, 0x2C2, 0x2C5, 0x2C6, 0x2D1, 0x2D7];

    /// <summary>Guards the two tables: peers' records and the bots' beat both write them.</summary>
    private readonly Lock gate = new();

    /// <summary>When each player's protection ends. A player with none is not in it.</summary>
    private readonly Dictionary<int, long> protectedUntil = [];

    /// <summary>The life state each player last reported.</summary>
    private readonly Dictionary<int, ActorLifeState> lifeStates = [];

    /// <summary>Reads the life state and motion of a player's own position record.</summary>
    /// <param name="characterId">Character of the player that wrote it.</param>
    /// <param name="body">The position body, of any length.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void NotePosition(int characterId, ReadOnlySpan<byte> body, long now)
    {
        if (ActorPoseUtils.Decode(body) is not { } pose)
        {
            return;
        }

        lock (gate)
        {
            NotePose(characterId, pose, now);
        }
    }

    private void NotePose(int characterId, ActorPose pose, long now)
    {
        var cameIntoPlay = pose.Life == ActorLifeState.Alive
            && (!lifeStates.TryGetValue(characterId, out var previous) || previous != ActorLifeState.Alive);
        lifeStates[characterId] = pose.Life;

        if (pose.Life != ActorLifeState.Alive)
        {
            protectedUntil[characterId] = NotRunning;
            return;
        }

        if (cameIntoPlay)
        {
            protectedUntil[characterId] = now + ProtectionMilliseconds;
            logger.LogDebug(
                "Character {CharacterId} came into play and is protected for {ProtectionMilliseconds} ms",
                characterId,
                ProtectionMilliseconds);
        }

        if (EndingMotions.Contains((int)pose.Motion))
        {
            End(characterId);
        }
    }

    /// <summary>Reads the action of a player's own state record.</summary>
    /// <param name="characterId">Character of the player that wrote it.</param>
    /// <param name="body">The state body.</param>
    public void NoteState(int characterId, ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty || (EndingActions >> (body[0] & ActorActionUtils.ActionMask) & 1) == 0)
        {
            return;
        }

        lock (gate)
        {
            // A player not in play yet keeps its protection: the timers read the action
            // only once the player is alive.
            if (lifeStates.GetValueOrDefault(characterId) == ActorLifeState.Alive)
            {
                End(characterId);
            }
        }
    }

    /// <summary>Whether no blow may touch a player yet.</summary>
    /// <param name="characterId">Character of the player.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the protection stands.</returns>
    public bool IsProtected(int characterId, long now)
    {
        lock (gate)
        {
            return protectedUntil.TryGetValue(characterId, out var until) && now < until;
        }
    }

    /// <summary>
    /// Holds every player's protection full again, because a round opens: each actor is
    /// made anew and is not in play until its first record says so.
    /// </summary>
    public void BeginRound()
    {
        lock (gate)
        {
            foreach (var characterId in lifeStates.Keys)
            {
                protectedUntil[characterId] = NotRunning;
            }

            lifeStates.Clear();
        }
    }

    /// <summary>Drops every player's protection, because the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            protectedUntil.Clear();
            lifeStates.Clear();
        }
    }

    /// <summary>Drops a player's protection, because the player has left the room.</summary>
    /// <param name="characterId">Character of the player that left.</param>
    public void Forget(int characterId)
    {
        lock (gate)
        {
            protectedUntil.Remove(characterId);
            lifeStates.Remove(characterId);
        }
    }

    private void End(int characterId)
    {
        if (protectedUntil.Remove(characterId))
        {
            logger.LogDebug("Character {CharacterId} acted and is protected no longer", characterId);
        }
    }
}
