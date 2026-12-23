namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Follows a record that is written at once when its body changes: the reference host
/// writes a new list on four frames, then once a second.
/// </summary>
/// <param name="opening">The body that counts as already written, or <c>null</c> for none.</param>
internal sealed class ChangedBodyRepeats(byte[]? opening)
{
    /// <summary>Frames a changed body is written on, as measured.</summary>
    private const int FramesAfterChange = 4;

    private byte[]? last = opening;
    private int repeats;

    /// <summary>Takes this frame's body, and says whether the change makes it due.</summary>
    /// <param name="body">The body as it stands.</param>
    /// <returns><c>true</c> on the frames that follow a change.</returns>
    public bool Next(byte[] body)
    {
        if (last is null || !body.AsSpan().SequenceEqual(last))
        {
            last = body;
            repeats = FramesAfterChange;
        }

        if (repeats == 0)
        {
            return false;
        }

        repeats--;
        return true;
    }
}
