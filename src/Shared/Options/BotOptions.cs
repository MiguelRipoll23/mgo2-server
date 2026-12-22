namespace Mgo2Server.Shared.Options;

/// <summary>
/// Options that state whether this host plays bots, which teams they fill and how
/// many there are.
/// </summary>
/// <remarks>
/// <b>The team setting is text, and it stays text here.</b> <c>BOT_TEAM</c> is read
/// as written and parsed by <c>BotOptionsUtils</c> at startup, so a misspelling is a
/// named startup fault rather than a silent fallback to a default the deployment did
/// not ask for.
/// </remarks>
public sealed class BotOptions
{
    /// <summary>
    /// Teams bots fill: <c>NONE</c>, <c>BOTH</c> or <c>ENEMY</c> (players versus bots). Parsed by
    /// <c>Mgo2Server.GameplayServer.Bots.BotOptionsUtils</c>.
    /// </summary>
    public string Team { get; set; } = "ENEMY";

    /// <summary>
    /// How many bots the room holds beside its players, the free seats permitting: a
    /// joining player always gets a bot's seat in a full room. Zero, the default,
    /// fills: every free seat under <c>BOTH</c>, one whole team under <c>ENEMY</c>.
    /// </summary>
    public int Count { get; set; }

    /// <summary>
    /// Interval between two population passes, in seconds. It is short because a
    /// bot that fills a slot has to leave it when a human joins, and the room's
    /// roster is the only thing that says a human did.
    /// </summary>
    public int PopulationIntervalSeconds { get; set; } = 5;
}
