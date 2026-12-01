namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How a bot's trigger spends its rounds: bursts as long and as far apart as a
/// real player's, with its weapon's own rate between the rounds.
/// </summary>
/// <remarks>
/// <b>Measured on players, not bots.</b> The capturing player's AK102 in
/// <c>.pcapngs/pcapng1</c> and <c>pcapng2</c> fires bursts of one to fifteen
/// rounds 92–156 ms apart, with 0.43–2.17 s between bursts of one fight, and a
/// semi-automatic weapon in <c>pcapng3</c> fires single rounds about a second apart
/// (<see cref="BotMarksmanshipUtils"/>). A burst never outlasts the magazine.
/// </remarks>
public static class BotBurstUtils
{
    /// <summary>
    /// Rounds a magazine holds: the <c>0x0F</c> the weapon pair starts at in
    /// <c>shooting-and-reloading.pcapng</c> and returns to after every reload.
    /// </summary>
    public const int MagazineRounds = 0x0f;

    /// <summary>
    /// How long a reload runs, in milliseconds.
    /// </summary>
    /// <remarks>
    /// <b>Measured on <c>.pcapngs/actions/shooting-and-reloading.pcapng</c>.</b>
    /// The nine-byte <c>0x0B</c> runs t+19.88 to 23.34, t+25.48 to 28.94 and
    /// t+41.81 to 45.27 — 3.43 to 3.47 s — with the weapon pair's ammo at
    /// <c>00</c> at the start and <c>0F</c> at the end.
    /// </remarks>
    public const int ReloadMilliseconds = 3_460;

    /// <summary>
    /// How long the <c>0x48</c> recovery beat holds, after a reload and after an
    /// engagement's last firing beat.
    /// </summary>
    /// <remarks>
    /// <c>shooting-and-reloading</c> writes the three-byte <c>08 FF 00</c> for six
    /// records, 0.17 s, at t+35.71 to 35.87 after one firing run;
    /// <c>stun-by-throwing-to-ground</c> slot 6 writes it from t+46.22, standing,
    /// the beat its trigger stops. Other runs go straight back to firing, so this
    /// is the beat behind an attack and not a second reload.
    /// </remarks>
    public const int RecoverMilliseconds = 170;

    /// <summary>
    /// Whether a round leaves the barrel this beat, and when the next one may.
    /// </summary>
    /// <remarks>
    /// The rounds left ride in <see cref="BotBodyState.BurstRemaining"/> and the
    /// next time the trigger may be pulled in
    /// <see cref="BotBodyState.NextShotMilliseconds"/>, so a bot that loses its
    /// enemy drops the rest of the burst and one that keeps it fires the next round
    /// at its weapon's rate.
    /// </remarks>
    /// <param name="body">The body whose trigger this is.</param>
    /// <param name="firing">Whether it has an enemy in range this beat.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when a round is fired now.</returns>
    public static bool Ready(BotBodyState body, bool firing, long now)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (!firing)
        {
            body.BurstRemaining = 0;
            return false;
        }

        if (now < body.NextShotMilliseconds)
        {
            return false;
        }

        if (body.BurstRemaining > 0)
        {
            body.BurstRemaining--;
        }
        else
        {
            body.BurstSize = Math.Clamp(BotMarksmanshipUtils.BurstRounds(body.Weapon), 1, Math.Max(1, body.MagazineRounds));
            body.BurstRemaining = body.BurstSize - 1;
        }

        body.NextShotMilliseconds = now
            + (body.BurstRemaining > 0
                ? BotMarksmanshipUtils.RoundIntervalMilliseconds()
                : BotMarksmanshipUtils.BurstPauseMilliseconds(body.Weapon));
        return true;
    }
}
