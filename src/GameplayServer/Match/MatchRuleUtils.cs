using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The rules a room's rotation can carry, and the names each is written under.
/// </summary>
/// <remarks>
/// <para>
/// <b>The ids are the replay decoder's and the names are its own.</b>
/// <c>docs/analysis/replay-console/rpdt.js</c> holds the <c>MODE_NAMES</c> table
/// <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2 measures a room's rotation
/// against — <c>0</c> DM, <c>1</c> TDM, <c>2</c> RES, <c>3</c> CAP, <c>4</c> SNE,
/// <c>5</c> BASE, <c>6</c> BOMB, <c>7</c> TSNE, <c>12</c> SDM, <c>13</c>
/// INTERVAL, <c>15</c> SCAP, <c>16</c> RACE — and the table below is that one
/// ported rather than a second spelling of the same rules. A configuration names
/// a rule the way the decoder and the documents do, and <see cref="Parse"/> is
/// where the name becomes the byte a rotation carries.
/// </para>
/// <para>
/// A name the table does not hold is refused rather than mapped onto a nearby id.
/// A room that runs a rule no client was told about is a room the client is not
/// in, so there is no sensible guess to make: <see cref="Parse"/> throws, and the
/// caller that has a name to resolve — a startup, with the whole process to stop
/// — decides what an unresolvable one costs.
/// </para>
/// </remarks>
public static class MatchRuleUtils
{
    /// <summary>Deathmatch, the rule a rotation writes as <c>0</c>.</summary>
    public const int Deathmatch = 0;

    /// <summary>Team Deathmatch, the rule a rotation writes as <c>1</c>.</summary>
    public const int TeamDeathmatch = 1;

    /// <summary>Rescue, the rule a rotation writes as <c>2</c>.</summary>
    public const int Rescue = 2;

    /// <summary>Capture, the rule a rotation writes as <c>3</c>.</summary>
    public const int Capture = 3;

    /// <summary>Sneaking, the rule a rotation writes as <c>4</c>.</summary>
    public const int Sneaking = 4;

    /// <summary>Base, the rule a rotation writes as <c>5</c>.</summary>
    public const int Base = 5;

    /// <summary>Bomb, the rule a rotation writes as <c>6</c>.</summary>
    public const int Bomb = 6;

    /// <summary>Team Sneaking, the rule a rotation writes as <c>7</c>.</summary>
    public const int TeamSneaking = 7;

    /// <summary>
    /// Stealth Deathmatch, the rule a rotation writes as <c>12</c>. It is the
    /// decoder's <c>SDM</c>, and the same rule the lobby's host environment calls
    /// Stealth Deathmatch.
    /// </summary>
    public const int StealthDeathmatch = 12;

    /// <summary>Interval, the rule a rotation writes as <c>13</c>.</summary>
    public const int Interval = 13;

    /// <summary>Sneaking Capture, the rule a rotation writes as <c>15</c>.</summary>
    public const int SneakingCapture = 15;

    /// <summary>Race, the rule a rotation writes as <c>16</c>.</summary>
    public const int Race = 16;

    /// <summary>
    /// Every rule a rotation can carry, in the decoder's own order, with the name
    /// it is written under.
    /// </summary>
    private static readonly (int Rule, string Name)[] Rules =
    [
        (Deathmatch, "DM"),
        (TeamDeathmatch, "TDM"),
        (Rescue, "RES"),
        (Capture, "CAP"),
        (Sneaking, "SNE"),
        (Base, "BASE"),
        (Bomb, "BOMB"),
        (TeamSneaking, "TSNE"),
        (StealthDeathmatch, "SDM"),
        (Interval, "INTERVAL"),
        (SneakingCapture, "SCAP"),
        (Race, "RACE"),
    ];

    /// <summary>The name a rule is written under, or <c>null</c> when the id is no rule.</summary>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns>The rule's name, or <c>null</c>.</returns>
    public static string? Name(int rule)
    {
        foreach (var entry in Rules)
        {
            if (entry.Rule == rule)
            {
                return entry.Name;
            }
        }

        return null;
    }

    /// <summary>
    /// The rule id a name states.
    /// </summary>
    /// <remarks>
    /// The name is matched without case, because the name is what a person writes
    /// in a configuration rather than a byte on a wire, and nothing about uppercase
    /// distinguishes one rule from another.
    /// </remarks>
    /// <param name="name">Rule name, as the decoder spells it.</param>
    /// <returns>The rule id.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the name is no rule.</exception>
    public static int Parse(string name) =>
        TryParse(name, out var rule)
            ? rule
            : throw new InvalidOperationException(
                $"'{name}' is not a rule a room's rotation can carry; it is one of {Names}.");

    /// <summary>
    /// Whether a name is one of the rules, and the id it states.
    /// </summary>
    /// <param name="name">Name to look up.</param>
    /// <param name="rule">Rule id the name states, or zero when it is no rule.</param>
    /// <returns><c>true</c> when the name is one of the rules.</returns>
    public static bool TryParse(string? name, out int rule)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            foreach (var entry in Rules)
            {
                if (string.Equals(entry.Name, name.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    rule = entry.Rule;
                    return true;
                }
            }
        }

        rule = 0;
        return false;
    }

    /// <summary>
    /// Whether a rule is played with sides, or with every player for itself.
    /// </summary>
    /// <remarks>
    /// <b>The rule decides it, and nothing else does.</b> Blood Bath is a map: the
    /// same map is a free-for-all under Deathmatch and a two-sided round under Team
    /// Deathmatch, so neither the map nor the side a row happens to hold can answer
    /// it. The rules a round is won by a side are Team Deathmatch, Rescue, Capture,
    /// Base, Bomb, Team Sneaking and Sneaking Capture; Deathmatch, Sneaking, Stealth
    /// Deathmatch, Interval and Race are every player for itself.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> when the rule is played with sides.</returns>
    public static bool HasTeams(int rule) =>
        rule is TeamDeathmatch or Rescue or Capture or Base or Bomb or TeamSneaking
            or SneakingCapture;

    /// <summary>Whether every player fights alone, whatever side its row states.</summary>
    /// <param name="rule">The rule.</param>
    /// <returns><c>true</c> for Deathmatch and Stealth Deathmatch.</returns>
    public static bool IsFreeForAll(int rule) => rule is Deathmatch or StealthDeathmatch;

    /// <summary>
    /// Whether a player who dies under a rule stands up again before the round ends.
    /// </summary>
    /// <remarks>
    /// The rule objects of Rescue, Team Sneaking and Stealth Deathmatch clear the
    /// respawn flag (bit 29 of the word at <c>+0x1c</c>; <c>StealthDeathmatch_Construct</c>,
    /// ELF <c>0x769418</c>). Under a clear flag the client's own <c>PlayerLifecycle_Tick</c>
    /// (<c>0x75B6E8</c>) makes its dead player a spectator, or a ghost when the room's
    /// settings carry the ghost flag <c>0x200</c>. A host only has to leave the dead down.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> when the dead come back within the round.</returns>
    public static bool Respawns(int rule) =>
        rule is not (Rescue or TeamSneaking or StealthDeathmatch);

    /// <summary>Whether a rule is practice: nobody dies or is knocked out, and both bars refill.</summary>
    /// <remarks>
    /// <c>PlayerHealth_IsPracticeRule</c> (ELF <c>0x823428</c>) answers for Interval, and for
    /// the opening phase of officer training, rule 10, which no rotation can carry.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> for Interval.</returns>
    public static bool IsPractice(int rule) => rule is Interval;

    /// <summary>
    /// Whether a round played under a rule counts toward a player's statistics.
    /// </summary>
    /// <remarks>
    /// The client's host decides it in its round-result commit (<c>0x7A8248</c> in the
    /// 1.36 build): under rules 9 (training), 10 (officer training), 11 (clan room)
    /// and 13 (Interval) it copies every player's live counters over their baseline
    /// before the round-end <c>0x4390</c> reports, so those reports carry zeros, and
    /// the rating pass and the skill gains are skipped under the same mask
    /// (<c>1 &lt;&lt; rule &amp; 0x2e00</c>).
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> when the round's counters are kept.</returns>
    public static bool CountsStatistics(int rule) =>
        rule is not (9 or 10 or 11 or Interval);

    /// <summary>Whether the game lets a round of a rule be played under an option.</summary>
    /// <remarks>
    /// The lobby script's create-game mask (<c>-ruleopt_bit</c>, stored by
    /// <c>Gcl_SetSelectableRules</c>, <c>0xA0C51C</c>) gives Sneaking no Drebin Points and
    /// Interval no option at all; every other rule has both.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <param name="option">The round's option.</param>
    /// <returns><c>true</c> when the game offers the option for the rule.</returns>
    public static bool AllowsOption(int rule, RoundOption option) => rule switch
    {
        Sneaking => !option.HasFlag(RoundOption.DrebinPoints),
        Interval => option == RoundOption.Normal,
        _ => true,
    };

    /// <summary>Whether the game gives a round of a rule its unique characters.</summary>
    /// <remarks>
    /// <c>P2P_ChooseUniqueCharacterHolders</c> (<c>0x77B918</c>) picks nobody while bit
    /// <c>0x04000000</c> of the rule object's flags (<c>+0x1C</c>) is set, and the constructors
    /// of Deathmatch, Stealth Deathmatch, Interval, Sneaking Capture and the training rules
    /// <c>10</c> and <c>11</c> set it.
    /// </remarks>
    /// <param name="rule">Rule id from a rotation triple.</param>
    /// <returns><c>true</c> when a team can have a unique character.</returns>
    public static bool AllowsUniqueCharacters(int rule) =>
        rule is not (Deathmatch or 10 or 11 or StealthDeathmatch or Interval or SneakingCapture);

    /// <summary>Every rule name, for an error message that tells a reader what to write.</summary>
    private static string Names => string.Join(", ", Rules.Select(entry => entry.Name));
}
