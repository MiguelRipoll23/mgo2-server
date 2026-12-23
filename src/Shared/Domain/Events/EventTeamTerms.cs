namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Who a team is open to, as its leader chose it on the create screen. The
/// joinable-team list applies these on the client, so a term that is not sent
/// back is a term that is not enforced.
/// </summary>
/// <param name="Stance">Stance of the team, one of the room stances.</param>
/// <param name="LevelLimitTolerance">Levels a member may be away from the base.</param>
/// <param name="LevelLimitBase">Level the limit is measured from.</param>
/// <param name="ClanIdentifier">Clan the team belongs to, or zero.</param>
/// <param name="ClanName">Name of that clan, or empty.</param>
public sealed record EventTeamTerms(
    int Stance,
    int LevelLimitTolerance,
    int LevelLimitBase,
    int ClanIdentifier,
    string ClanName)
{
    /// <summary>Stance that admits the leader's clan only.</summary>
    public const int ClanMembersStance = 9;

    /// <summary>Option bit marking a team affiliated with the leader's clan.</summary>
    public const int ClanAffiliationFlag = 0x02;

    /// <summary>Terms of a team anyone may join.</summary>
    public static EventTeamTerms Open { get; } = new(0, 0, 0, 0, string.Empty);

    /// <summary>Whether a team with these options carries its leader's clan.</summary>
    /// <param name="flagBits">Option bits of the team.</param>
    /// <param name="stance">Stance of the team.</param>
    public static bool NamesClan(int flagBits, int stance) =>
        stance == ClanMembersStance || (flagBits & ClanAffiliationFlag) != 0;
}
