namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Reads the two records a client reports its round's own set with: the equipped skills
/// (<c>1d</c>) and the gear (<c>22</c>) of the operations stream.
/// </summary>
/// <remarks>
/// A player can save skill sets for chosen rules and gear sets for chosen stages. When a
/// round is prepared the client picks the matching set (<c>SkillSet_ApplyForRule</c>, ELF
/// <c>0xC2C5D8</c>, and <c>GearSet_ApplyForStage</c>, <c>0xC2CB60</c>) and tells the host,
/// which writes it into the player's state block for the room to read
/// (<c>P2P_ApplyOpcode1DRecord</c>, <c>0x7578C8</c>, fields <c>0x148</c> on, and
/// <c>0x780668</c>, field <c>0x131</c>).
/// </remarks>
public static class ReportedLoadoutBodiesUtils
{
    /// <summary>Length of a skill record: <c>1d slot index skill level experience(2)</c>.</summary>
    public const int SkillLength = 7;

    /// <summary>Skill places a client reports, one record each.</summary>
    public const int SkillPlaces = 5;

    /// <summary>Length of a gear record: <c>22 slot</c> and twenty bytes.</summary>
    public const int GearLength = 22;

    /// <summary>
    /// Where each byte of the gear record goes in the appearance block: face, upper, lower,
    /// face paint and the two garment colours first, then head to feet colour, then the two
    /// accessory colours. Gender, voice and pitch are not part of a gear set.
    /// </summary>
    private static readonly int[] AppearanceOffsets =
        [13, 14, 15, 16, 17, 18, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 21, 22];

    /// <summary>Reads one skill record.</summary>
    /// <param name="body">Body of an inbound operations record.</param>
    /// <param name="place">The skill's place, 0 to 4.</param>
    /// <param name="skill">The skill, or <c>null</c> for an empty place.</param>
    /// <returns><c>true</c> when the body is a skill record this host can publish.</returns>
    public static bool TryReadSkill(ReadOnlySpan<byte> body, out int place, out LobbySkill? skill)
    {
        place = 0;
        skill = null;
        if (body.Length != SkillLength || body[2] >= SkillPlaces)
        {
            return false;
        }

        place = body[2];
        if (body[3] == 0)
        {
            return true;
        }

        if (body[3] > LoadoutFramesUtils.MaximumSkillIdentifier
            || body[4] is < 1 or > LoadoutFramesUtils.MaximumSkillLevel)
        {
            return false;
        }

        skill = new LobbySkill(body[3], body[4]);
        return true;
    }

    /// <summary>Writes a gear record over an appearance block.</summary>
    /// <param name="body">Body of an inbound operations record.</param>
    /// <param name="appearance">The player's present appearance block.</param>
    /// <param name="updated">The block with the reported gear.</param>
    /// <returns><c>true</c> when both have the length they must have.</returns>
    public static bool TryApplyGear(ReadOnlySpan<byte> body, ReadOnlySpan<byte> appearance, out byte[] updated)
    {
        updated = appearance.ToArray();
        if (body.Length != GearLength || appearance.Length != LoadoutFramesUtils.AppearanceLength)
        {
            return false;
        }

        for (var index = 0; index < AppearanceOffsets.Length; index++)
        {
            updated[AppearanceOffsets[index]] = body[index + 2];
        }

        return true;
    }
}
