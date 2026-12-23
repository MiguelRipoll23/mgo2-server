namespace Mgo2Server.GameplayServer.Hud;

/// <summary>
/// The music Snake plays in Sneaking, which the whole room hears.
/// </summary>
/// <remarks>
/// Snake's client sends <c>26 &lt;track&gt;</c> when its player picks a song
/// (<c>MusicPlayer_SelectTrack</c>, ELF <c>0xB8A060</c>) and the host sends it to everyone as
/// a record of its own. A client that is already playing the track does nothing
/// (<c>Music_Play</c>, <c>0x627E8</c>), so it can be repeated for the players who come in later.
/// </remarks>
public sealed class SnakeMusicService
{
    /// <summary>The highest track a client plays.</summary>
    private const byte LastTrack = 0x49;

    private byte? snake;
    private byte track;
    private bool changed;

    /// <summary>Takes the track a player picked.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="picked">The track, or zero to stop the music.</param>
    /// <returns><c>true</c> when the player is Snake and the track is one the client has.</returns>
    public bool Note(byte slot, byte picked)
    {
        if (slot != snake || picked > LastTrack)
        {
            return false;
        }

        changed = true;
        track = picked;
        return true;
    }

    /// <summary>Follows who Snake is. The music of the one before goes with them.</summary>
    /// <param name="slot">Snake's slot, or <c>null</c> when the round has none.</param>
    public void Follow(byte? slot)
    {
        if (slot == snake)
        {
            return;
        }

        // Clients keep playing until they are told to stop.
        changed = track != 0;
        snake = slot;
        track = 0;
    }

    /// <summary>The track, when it changed since the last call.</summary>
    /// <returns>The record's body, or <c>null</c>.</returns>
    public byte[]? DrainChange()
    {
        if (!changed)
        {
            return null;
        }

        changed = false;
        return Body();
    }

    /// <summary>The track being played, for the players who came in later.</summary>
    /// <returns>The record's body, or <c>null</c> when nothing plays.</returns>
    public byte[]? Restate() => track == 0 ? null : Body();

    /// <summary>Forgets the music, because the room has emptied.</summary>
    public void Reset()
    {
        snake = null;
        track = 0;
        changed = false;
    }

    private byte[] Body() => [(byte)HudRecordType.SnakeMusic, track];
}
