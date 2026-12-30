using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Chooses what a bot carries for a life, from what a player in its place could
/// choose: the rule's weapon menu for its side less what the room locks and the game's
/// settings hold back.
/// </summary>
/// <param name="roundState">The room's round, which names the rule and options played.</param>
/// <param name="matchSettings">The room's settings, which hold its restrictions and sides.</param>
/// <param name="unlocks">The weapons the game's settings open to a bot.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotWeaponSelectionService(
    MatchRoundStateService roundState,
    MatchSettingsService matchSettings,
    BotWeaponUnlockService unlocks,
    ILogger<BotWeaponSelectionService> logger)
{
    /// <summary>Chooses a bot's loadout for the round the room is on.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="life">Which life of the bot this is.</param>
    /// <returns>The loadout.</returns>
    public BotLoadout Choose(BotParticipant bot, int life)
    {
        ArgumentNullException.ThrowIfNull(bot);

        var rule = roundState.RoundSettings?.Rule ?? matchSettings.CurrentRule;
        var options = roundState.RoundSettings?.RoundOptions ?? matchSettings.CurrentRoundOptions;
        var isAttacker = bot.Team == RuleObjectiveUtils.AttackerOf(matchSettings.ActiveSidesSwapped);
        var loadout = BotWeaponLoadoutUtils.Choose(
            bot.Role,
            WeaponMenuUtils.For(rule, options, isAttacker),
            matchSettings.RoomBody.WeaponRestrictions,
            life,
            unlocks.IsPatriotOpen);
        logger.LogDebug(
            "Bot {BotName} carries {Loadout} on side {Side} of rule {Rule} with options {Options}",
            bot.Name,
            loadout,
            bot.Team,
            rule,
            options);
        return loadout;
    }
}
