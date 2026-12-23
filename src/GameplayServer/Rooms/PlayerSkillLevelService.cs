using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>Answers which level of a skill the player in a slot has equipped.</summary>
/// <param name="roster">The room's members and their slots.</param>
/// <param name="profiles">The characters' saved skills, kept in memory since their handshake.</param>
public sealed class PlayerSkillLevelService(RoomRosterService roster, CharacterProfileCacheService profiles)
{
    /// <summary>The level of a skill.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="skill">The skill.</param>
    /// <returns>The level, or zero when it is not equipped or the profile is still being read.</returns>
    public int LevelOf(byte slot, SkillIdentifier skill)
    {
        if (roster.Snapshot().FirstOrDefault(member => member.SessionSlot == slot) is not { } member)
        {
            return 0;
        }

        if (member.ReportedSkills is { } reported)
        {
            return reported.FirstOrDefault(equipped => equipped.Identifier == (byte)skill)?.Level ?? 0;
        }

        if (profiles.GetAsync(member.CharacterId) is not { IsCompletedSuccessfully: true } read
            || !LoadoutFramesUtils.TrySkillsOf(read.Result.EquippedSkills, out var skills))
        {
            return 0;
        }

        return skills.FirstOrDefault(equipped => equipped.Identifier == (byte)skill)?.Level ?? 0;
    }
}
