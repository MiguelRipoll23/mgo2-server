using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Domain.Rewards;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Rooms;

/// <summary>
/// Pays the players of a player-hosted room for the rounds its host reports. A dedicated
/// room reports none here: its own server pays them.
/// </summary>
/// <param name="gameService">Service that owns the rooms.</param>
/// <param name="characterService">Service that owns the host's room settings.</param>
/// <param name="roundRewards">Service that pays a round.</param>
/// <param name="rewardNotices">Service that tells the player.</param>
public sealed class HostedRoundRewardService(
    GameService gameService,
    CharacterService characterService,
    RoundRewardService roundRewards,
    RewardNoticeService rewardNotices)
{
    /// <summary>Pays the player a report describes, when the round counts.</summary>
    /// <param name="session">Connection the report arrived on.</param>
    /// <param name="outcome">Report that was applied.</param>
    /// <param name="cancellationToken">Token that cancels the work.</param>
    public async Task PayAsync(
        TcpSession session,
        RoundStatisticsOutcome outcome,
        CancellationToken cancellationToken)
    {
        if (!outcome.Applied || !outcome.Completed || outcome.Aborted || outcome.GameIdentifier <= 0)
        {
            return;
        }

        // Only the room's host pays anybody: a player that reported itself would
        // otherwise set its own balance.
        var game = await gameService.FindByIdAsync(outcome.GameIdentifier, cancellationToken);
        if (game is null || game.HostIdentifier != session.CharacterIdentifier)
        {
            return;
        }

        var settings = await characterService.FindHostSettingsAsync([game.HostIdentifier], cancellationToken);
        if (settings.GetValueOrDefault(game.HostIdentifier) is { NonStat: true })
        {
            return;
        }

        var reward = await roundRewards.PayAsync(
            outcome.TargetIdentifier,
            outcome.Score,
            outcome.RoundsWon > 0,
            cancellationToken);
        await rewardNotices.SendAsync(reward, cancellationToken);
    }
}
