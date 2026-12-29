using Mgo2Server.Shared.Domain.GlobalSettings;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Characters;

/// <summary>Applies the settings of the whole game to the content a character is told it has.</summary>
public static class UnlockedContentUtils
{
    private static readonly (string Setting, UnlockedContent Content)[] ContentBySetting =
    [
        (GlobalSettingsUtils.Patriot, UnlockedContent.Patriot),
        (GlobalSettingsUtils.PatriotForEveryone, UnlockedContent.PatriotForEveryone),
        (GlobalSettingsUtils.LockOnOption, UnlockedContent.LockOnOption),
        (GlobalSettingsUtils.QuickJoin, UnlockedContent.QuickJoin),
        (GlobalSettingsUtils.IceboundInferno, UnlockedContent.IceboundInferno),
        (GlobalSettingsUtils.RewardPoints, UnlockedContent.RewardPoints),
        (GlobalSettingsUtils.GradePointRanking, UnlockedContent.GradePointRanking),
        (GlobalSettingsUtils.TournamentListChart, UnlockedContent.TournamentListChart),
        (GlobalSettingsUtils.EventTeamChart, UnlockedContent.EventTeamChart),
        (GlobalSettingsUtils.MgoEyes, UnlockedContent.MgoEyes),
    ];

    /// <summary>The content the settings leave every character with.</summary>
    /// <param name="settings">Whether each setting is on, by name.</param>
    public static UnlockedContent Resolve(IReadOnlyDictionary<string, bool> settings)
    {
        var content = FeatureFlags.Content;
        foreach (var (setting, bit) in ContentBySetting)
        {
            content = settings[setting] ? content | bit : content & ~bit;
        }

        // The one bit that takes something away: it is set while the shop is off.
        return settings[GlobalSettingsUtils.RewardShop]
            ? content & ~UnlockedContent.RewardShopClosed
            : content | UnlockedContent.RewardShopClosed;
    }
}
