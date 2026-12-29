using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.Characters;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The rating pass a host runs as a round closes: it moves each player's experience, and so
/// the level the briefing after the round shows.
/// </summary>
/// <remarks>
/// <para>
/// The client's host skips it in a room that records no stats and under the rules that count
/// none (<c>Match_HostCommitRoundResult</c>, ELF <c>0x7A8248</c>), and so does this one. It
/// rates Survival and Tournament rooms: the only event record it skips is one of lobby
/// subtype 1, free battle, which this server never deals.
/// </para>
/// <para>
/// That host moves a second rating by the same sums, the grade points (state <c>0x12e</c>).
/// It sends them to no client and only reports them to the lobby, where this server's grade
/// points are the experience itself, so there is no second figure to keep.
/// </para>
/// <para>
/// A bot is an opponent like any other, at the experience of the level it is shown at, but
/// its own level is its difficulty and is not moved.
/// </para>
/// </remarks>
/// <param name="score">The room's score, which ranks the players.</param>
/// <param name="roster">The room's players.</param>
/// <param name="profiles">The characters' saved experience.</param>
/// <param name="botDifficulty">The level each bot is shown at.</param>
/// <param name="matchSettings">The room's settings, which say whether stats are recorded.</param>
/// <param name="characters">Owner of the characters' experience.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class MatchRatingService(
    MatchScoreService score,
    RoomRosterService roster,
    CharacterProfileCacheService profiles,
    BotDifficultyService botDifficulty,
    MatchSettingsService matchSettings,
    CharacterService characters,
    ILogger<MatchRatingService> logger)
{
    /// <summary>The record that states the last round's changes, or <c>null</c> when it moved none.</summary>
    public byte[]? LastRoundRecord { get; private set; }

    /// <summary>
    /// Rates the round that has just been awarded: queues each player's new experience for
    /// the scoreboard, keeps the changes for the peers and saves the players' rows.
    /// </summary>
    /// <param name="slots">The round's players, by slot and side.</param>
    public async Task RateRoundAsync(IReadOnlyList<LobbyTeamSlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);

        LastRoundRecord = null;
        try
        {
            if (!matchSettings.RecordStats
                || score.PlayedRule is not { } rule
                || !MatchRuleUtils.CountsStatistics(rule))
            {
                return;
            }

            var members = new Dictionary<byte, RosterMember>();
            var players = new List<RatedPlayer>();
            foreach (var member in roster.Snapshot())
            {
                var points = score.RoundScoreOf(member.SessionSlot);
                if (slots.FirstOrDefault(slot => slot.Slot == member.SessionSlot) is not { } seat
                    || !IsRated(seat, points)
                    || await ExperienceOfAsync(member) is not { } experience)
                {
                    continue;
                }

                members[member.SessionSlot] = member;
                players.Add(new RatedPlayer(member.SessionSlot, experience, points));
            }

            Publish(members, players, ExperienceRatingUtils.Rate(players));
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The round's experience could not be rated");
        }
    }

    /// <summary>
    /// Whether the pass ranks a player: everybody on one of the two sides, and in a round
    /// without sides whoever scored. Sneaking's third side is not ranked.
    /// </summary>
    private static bool IsRated(LobbyTeamSlot seat, int points) =>
        !seat.IsSpectator && (seat.Team is 0 or 1 || (seat.Team is null && points != 0));

    // The saved row and not the figure the player's client states: the result is saved.
    private async Task<int?> ExperienceOfAsync(RosterMember member) =>
        member.IsBot
            ? botDifficulty.ExperienceOf(member.CharacterId)
            : member.RatedExperience ?? (await profiles.GetAsync(member.CharacterId)).Experience;

    private void Publish(
        Dictionary<byte, RosterMember> members,
        List<RatedPlayer> players,
        IReadOnlyDictionary<byte, int> rated)
    {
        var changes = new Dictionary<byte, int>();
        foreach (var player in players)
        {
            var member = members[player.Slot];
            if (member.IsBot || !rated.TryGetValue(player.Slot, out var experience))
            {
                continue;
            }

            changes[player.Slot] = experience - player.Experience;
            score.NoteExperience(player.Slot, experience);

            // The next briefing's loadouts state this figure, which is where its levels
            // come from (LobbyLoadoutService).
            member.RatedExperience = experience;
            member.AnnouncedExperience = experience;
            _ = SaveAsync(member.CharacterId, experience);
            logger.LogInformation(
                "Character {CharacterIdentifier} goes from {Before} to {After} experience: level {LevelBefore} to "
                + "{LevelAfter}, on a round score of {Score}",
                member.CharacterId,
                player.Experience,
                experience,
                LevelUtils.CalculateLevel(player.Experience),
                LevelUtils.CalculateLevel(experience),
                player.Score);
        }

        if (changes.Count > 0)
        {
            LastRoundRecord = RatingRecordBodiesUtils.Build(changes);
        }
    }

    private async Task SaveAsync(int characterIdentifier, int experience)
    {
        try
        {
            await characters.AddExperienceAsync(characterIdentifier, experience);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "The experience {Experience} of character {CharacterIdentifier} could not be saved",
                experience,
                characterIdentifier);
        }
    }
}
