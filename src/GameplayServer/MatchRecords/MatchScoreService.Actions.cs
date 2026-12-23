using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The actions a player's own records show and its round report counts: rolls, salutes,
/// cardboard boxes and radio messages. None of them scores.
/// </summary>
/// <remarks>
/// A record repeats the action for as long as it lasts, so each is counted when it starts.
/// </remarks>
public sealed partial class MatchScoreService
{
    private readonly Dictionary<byte, ActorMotion> lastMotions = [];
    private readonly HashSet<byte> saluting = [];

    /// <summary>Reads the motion of a player's position record.</summary>
    /// <param name="slot">Slot of the player that wrote it.</param>
    /// <param name="body">The position body.</param>
    public void NoteMotion(byte slot, ReadOnlySpan<byte> body)
    {
        if (ActorPoseUtils.Decode(body) is not { } pose)
        {
            return;
        }

        var previous = lastMotions.GetValueOrDefault(slot);
        lastMotions[slot] = pose.Motion;
        if (!roundState.IsOpen)
        {
            return;
        }

        if (pose.Motion == ActorMotion.ForwardRoll && previous != ActorMotion.ForwardRoll)
        {
            RowOf(slot).Rolls++;
        }

        if (IsInBox(pose.Motion) && !IsInBox(previous))
        {
            RowOf(slot).BoxUses++;
        }
    }

    /// <summary>Reads the action of a player's state record.</summary>
    /// <param name="slot">Slot of the player that wrote it.</param>
    /// <param name="body">The state body.</param>
    public void NoteAction(byte slot, ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
        {
            return;
        }

        if ((ActorAction)(body[0] & ActorActionUtils.ActionMask) != ActorAction.SopLink)
        {
            saluting.Remove(slot);
        }
        else if (saluting.Add(slot) && roundState.IsOpen)
        {
            RowOf(slot).Salutes++;
        }
    }

    /// <summary>Counts a preset radio message.</summary>
    /// <param name="slot">Slot of the player that sent it.</param>
    public void NotePresetRadioMessage(byte slot)
    {
        if (slot > 0 && roundState.IsOpen)
        {
            RowOf(slot).PresetRadioMessages++;
        }
    }

    /// <summary>Counts a text message.</summary>
    /// <param name="slot">Slot of the player that sent it.</param>
    public void NoteTextMessage(byte slot)
    {
        if (slot > 0 && roundState.IsOpen)
        {
            RowOf(slot).TextMessages++;
        }
    }

    /// <summary>Whether a motion belongs to the client's cardboard box plug-in.</summary>
    private static bool IsInBox(ActorMotion motion) => motion is >= ActorMotion.BoxStill and <= ActorMotion.BoxLeaveMoving;
}
