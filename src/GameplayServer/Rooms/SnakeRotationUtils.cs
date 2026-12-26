using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The rotation a room states to its Snake, whose Sneaking rounds carry no Drebin Points
/// so his client hands him his whole set.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client breaks his set on a Drebin Points round.</b> His stage list is
/// CHAFF G., STUN G., MAGAZINE, Mk. 2, M4 CUSTOM and MOSIN-NAGANT whatever the option.
/// With the option on, <c>Gcl_WpMng_SetWeaponList</c> (MGO2.ELF <c>0xB25840</c>) puts a
/// "none" entry first in every family, his included, and the Snake branch of
/// <c>WeaponMenu_Accept</c> (<c>0xB2CE10</c>) grants a family's entries up to the first
/// zero. He gets nothing from his lists and keeps only the one weapon per family he held.
/// </para>
/// <para>
/// <b>The option is taken away for his client only.</b> It reads the option from the
/// rotation triples (<see cref="RoundStateField.Rotation"/>) as it loads the stage, so the
/// round open's hold states them without it to the Snake and as they are to everyone else.
/// **[I]** no capture shows a host doing this: no recorded Sneaking round has the option.
/// </para>
/// </remarks>
public static class SnakeRotationUtils
{
    /// <summary>Whether a rotation has a Sneaking entry played for Drebin Points.</summary>
    /// <param name="rotation">The room's rotation.</param>
    /// <returns><c>true</c> when the Snake is told a rotation of his own.</returns>
    public static bool IsNeeded(IReadOnlyList<MatchRotationEntry> rotation)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        return rotation.Any(IsSneakingForDrebinPoints);
    }

    /// <summary>The rotation as the Snake's client is told it.</summary>
    /// <param name="rotation">The room's rotation.</param>
    /// <returns>The rotation, its Sneaking entries without Drebin Points.</returns>
    public static IReadOnlyList<MatchRotationEntry> ForSnake(IReadOnlyList<MatchRotationEntry> rotation)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        return
        [
            .. rotation.Select(entry => IsSneakingForDrebinPoints(entry)
                ? entry with { RoundOptions = entry.RoundOptions & ~RoundOption.DrebinPoints }
                : entry),
        ];
    }

    /// <summary>
    /// A state transfer with the rotation's sixteen triples added to it, which is room
    /// state field 2.
    /// </summary>
    /// <param name="transfer">
    /// The transfer to add them to. It carries field 0, whose byte the triples follow, and
    /// not field 1.
    /// </param>
    /// <param name="rotation">The rotation to state.</param>
    /// <returns>The record body.</returns>
    public static byte[] AddRotation(byte[] transfer, IReadOnlyList<MatchRotationEntry> rotation)
    {
        ArgumentNullException.ThrowIfNull(transfer);
        ArgumentNullException.ThrowIfNull(rotation);

        const int expectedFields = 1 << (int)RoundStateField.RoomState;
        const int checkedFields = 0b111;
        if ((transfer[RoundStateBodiesUtils.MapOffset] & checkedFields) != expectedFields)
        {
            throw new ArgumentException("The transfer carries field 0 and neither field 1 nor 2", nameof(transfer));
        }

        var body = new List<byte>(transfer[..(RoundStateBodiesUtils.ValueOffset + 1)]);
        body[RoundStateBodiesUtils.MapOffset] |= 1 << (int)RoundStateField.Rotation;
        RoomStateRegionUtils.WriteRotationTriples(body, rotation);
        body.AddRange(transfer[(RoundStateBodiesUtils.ValueOffset + 1)..]);
        return [.. body];
    }

    private static bool IsSneakingForDrebinPoints(MatchRotationEntry entry) =>
        entry.Rule == MatchRuleUtils.Sneaking && entry.RoundOptions.HasFlag(RoundOption.DrebinPoints);
}
