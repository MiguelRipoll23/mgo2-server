using Mgo2Server.Shared.Options;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The last fourteen bytes of the settings block a dedicated host states: the times and
/// rounds the seventeen-word bank has no place for, then the host-options byte.
/// </summary>
/// <remarks>
/// The order is block <c>+0xBE</c> to <c>+0xCB</c>: SDM time and rounds, the interval's
/// time, DM rounds, SCAP time and rounds, RACE time and rounds, an unread byte, the
/// host options and four unread bytes.
/// </remarks>
public static class HostSettingsTailUtils
{
    private const int Length = 14;
    private const int HostOptionsIndex = 9;
    private const int WithoutSneakingCaptureExtraTimeBit = 0x01;
    private const int WithoutRaceExtraTimeBit = 0x04;

    /// <summary>Builds the bytes from the values the rounds are opened with.</summary>
    /// <param name="options">Options of this instance, which state the room.</param>
    /// <returns>The fourteen bytes. The stats bit is the settings row's own column.</returns>
    public static byte[] Build(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var ruleTimers = MatchSettingsUtils.RuleTimers(options);
        var tail = new byte[Length];
        tail[0] = Minutes(ruleTimers, MatchRuleUtils.StealthDeathmatch);
        tail[1] = Byte(options.GameplayServerStealthDeathmatchRounds);
        tail[2] = Minutes(ruleTimers, MatchRuleUtils.Interval);
        tail[3] = Byte(options.GameplayServerDeathmatchRounds);
        tail[4] = Minutes(ruleTimers, MatchRuleUtils.SneakingCapture);
        tail[5] = Byte(options.GameplayServerSneakingCaptureRounds);
        tail[6] = Minutes(ruleTimers, MatchRuleUtils.Race);
        tail[7] = Byte(MatchRoundPlanUtils.SwappedRounds(options.GameplayServerRaceRounds));

        // The gameplay body states these two as "extra time on"; the block's bits are the inverse.
        tail[HostOptionsIndex] = (byte)(
            (options.GameplayServerHostFlag0 ? 0 : WithoutSneakingCaptureExtraTimeBit)
            | (options.GameplayServerHostFlag2 ? 0 : WithoutRaceExtraTimeBit));
        return tail;
    }

    private static byte Minutes(int[] ruleTimers, int rule) =>
        Byte(MatchRotationUtils.TimeLimitMinutes(ruleTimers, rule));

    private static byte Byte(int value) => (byte)Math.Clamp(value, 0, byte.MaxValue);
}
