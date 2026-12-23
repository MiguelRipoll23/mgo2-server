namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The SOP link pair with the round's links in it: who is linked with whom under the
/// first class, and the links an enemy has hacked under the other.
/// </summary>
/// <remarks>
/// A briefing's pair is the empty list under both classes
/// (<see cref="MatchRecordFramesUtils.RulesPair"/>). Class <c>0x01</c> names each
/// hacked link, the link that hacked it and the hacker's slot
/// (<c>SopLink_WriteHacks</c>, ELF <c>0x819770</c>). No capture holds a hack: it is empty in
/// all 8 395 of its records.
/// </remarks>
public static class RulesPairFramesUtils
{
    /// <summary>The pair the round publishes.</summary>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="links">The link list, already encoded (<see cref="Rules.SopLinkBodiesUtils"/>).</param>
    /// <param name="hacks">The list of hacked links, already encoded.</param>
    /// <returns>The two records, in the order a frame carries them.</returns>
    public static List<MatchRecordFramesUtils.RecordMessage> RulesPair(
        MatchRecordGenerationUtils generation,
        byte[] links,
        byte[] hacks) =>
    [
        new(generation.RulesRoster, links, MatchRecordFramesUtils.RulesRosterMemberListClass),
        new(generation.RulesRoster, hacks, MatchRecordFramesUtils.RulesRosterEmptyListClass),
    ];
}
