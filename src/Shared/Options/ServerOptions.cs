using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.Shared.Options;

/// <summary>
/// Options that describe how this server runs. Every one of them is read from
/// a single upper-case environment variable.
/// </summary>
public sealed partial class ServerOptions
{
    /// <summary>
    /// The default rotation, round for round: nine rounds over five rules
    /// and seven maps, as <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §1 reads the
    /// <c>0x4313</c> reply's sixteen triples.
    /// </summary>
    private const string DefaultRotation =
        "BASE@Midtown Maelstrom, BOMB@Gronznyj Grad, CAP@Coppertown Conflict, RACE@Ambush Alley, "
        + "CAP@Blood Bath, TDM@Urban Ultimatum, RES@Virtuous Vista, TDM@Forest Firefight, "
        + "BASE@Hazard House";

    /// <summary>
    /// The default seventeen per-rule words: five minutes and two rounds for
    /// every rule the reply states a pair for, a fifty-ticket TDM and a thirty-ticket
    /// DM.
    /// </summary>
    private const string DefaultRuleTimers = "5,2,5,2,5,2,5,2,50,5,30,5,2,5,2,5,2";

    /// <summary>Backing field for <see cref="GameplayServerCharacterName"/>.</summary>
    private string? gameplayServerCharacterName;

    /// <summary>
    /// Private address of this machine on the network the game clients share.
    /// Leaving it unset answers every local domain with the wildcard address,
    /// which only reaches a client running on the same machine.
    /// </summary>
    public string? AdvertisedAddress { get; set; }

    /// <summary>
    /// Hostname of the site a host signs in at to make their game joinable from
    /// outside the network the players share, with no trailing slash. It has no
    /// default: a deployment without such a site is never told about one it does
    /// not have, and the line is simply not sent.
    /// </summary>
    public string? ExternalWebHostname { get; set; }

    /// <summary>
    /// Interval in minutes between two heartbeats of a lobby row, and how long a
    /// lobby list that was read is served before it is read again. Every other
    /// timing of the lobby lifecycle is derived from it. It is the slowest beat
    /// this server runs, because a lobby container is a process that answers for
    /// itself; a room is kept alive by its host's ping report and a player by a
    /// much shorter one, so neither borrows this interval.
    /// </summary>
    public int LobbiesRefreshIntervalMinutes { get; set; } = 60;

    /// <summary>Port of the dedicated UDP gameplay host, when this instance runs one.</summary>
    public int GameplayServerPort { get; set; } = 5731;

    /// <summary>
    /// Address the dedicated host announces to peers. Defaults to the advertised
    /// address of this instance, and to loopback when no advertised address is
    /// configured.
    /// </summary>
    public string? PublicHostAddress { get; set; }

    /// <summary>
    /// Address the gameplay host puts in its own handshake and publishes as its
    /// peer-to-peer endpoint. It is derived from <see cref="PublicHostAddress"/>
    /// so the address a peer is told in a handshake and the one a joining client
    /// is handed in the join result cannot drift apart.
    /// <para>
    /// Neither may be the address a datagram arrived from. Behind a load
    /// balancer that is the balancer's own address, which a peer cannot dial
    /// back; the wildcard falls back to loopback because it is no more dialable.
    /// </para>
    /// </summary>
    public string GameplayServerAdvertisedAddress =>
        PublicHostAddress ?? (AnnouncedIpAddress is "0.0.0.0" ? "127.0.0.1" : AnnouncedIpAddress);

    /// <summary>
    /// Private (LAN) address the dedicated host writes as the second pair of
    /// its own handshake and roster records. Left unset, the machine's private
    /// address is detected and <c>192.168.1.15</c> answers when none can be
    /// read, so a recorded host's public-first, private-second pair is
    /// reproduced without a setting.
    /// </summary>
    public string? GameplayServerPrivateAddress { get; set; }

    /// <summary>Name of the lobby the gameplay server publishes its match in.</summary>
    public string GameplayLobbyName { get; set; } = "Free Battle";

    /// <summary>
    /// Name of the room the gameplay server publishes. It is the name a client
    /// sees in its room list and the one the host's own settings row states.
    /// <para>
    /// <b>Unset is <c>server-&lt;port&gt;</c>, not a recording's name.</b> The port is
    /// unique and stable for a deployment, so a host that is told nothing still
    /// publishes a room no other host can collide with, and the name says which
    /// room it is — the same shape the character name takes
    /// (<see cref="GameplayServerCharacterName"/>, against
    /// <see cref="GameplayServerRoomName"/>). A blank name reads as none for the
    /// same reason: a room is never published under a name no client can show.
    /// </para>
    /// </summary>
    public string? GameplayServerGameName { get; set; }

    /// <summary>Comment the room is listed with, which describes it in the room list.</summary>
    public string GameplayServerGameComment { get; set; } = "Gameplay server";

    /// <summary>
    /// The rounds the gameplay server's room plays, in order, written as the
    /// rotation the client's own room screen writes: one <c>RULE@Map</c> pair per
    /// round, separated by commas.
    /// <para>
    /// The rule is named the way the replay console and
    /// <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> name rules (<c>TDM</c>,
    /// <c>TSNE</c>, <c>CAP</c>, <c>SCAP</c>, <c>BASE</c>, <c>BOMB</c>, <c>RACE</c>…) and the map
    /// the way a player knows it (<c>Blood Bath</c>) or the stage the disc ships it
    /// as (<c>n007a</c>). Both tables are ported in <see cref="MatchRuleUtils"/> and
    /// <see cref="MatchMapUtils"/>.
    /// </para>
    /// <para>
    /// <b>It is a rotation and not one rule on one map.</b> The room plays one
    /// entry per round, entry zero first, and starts again at the top once it runs
    /// out (<c>MatchSettings.Round</c>), which is what the recorded rooms do: the
    /// briefing this host follows files nine rounds across five rules and seven
    /// maps. The row the lobby hands a browsing client is this same list, so the
    /// rotation a player sees and the rounds this host opens are one setting.
    /// A name that is no rule or no map stops the process at startup, because the
    /// round it would open is one the client is not in.
    /// </para>
    /// </summary>
    public string GameplayServerRotation { get; set; } = DefaultRotation;

    /// <summary>
    /// Peer identifier this host writes into its handshake reply, or a negative
    /// value (the default) to answer with its own character identifier.
    /// <para>
    /// The joining client accepts a reply only when its <c>peer_id</c> equals the
    /// host identifier it dialled with, and it dials with the first word of the
    /// current room record's player slot 0. A Survival or Tournament join is dialled straight
    /// after the team-game-assigned push (<c>0x4961</c>), whose handler wipes that
    /// record and sets only its game id, and the client then skips the game-details
    /// request because the ids match — so the slot is still zero and the client
    /// expects <c>0</c>. Setting this to <c>0</c> on the Survival and Tournament hosts
    /// answers what that client asks for; every other host keeps the default.
    /// </para>
    /// </summary>
    public int GameplayServerHandshakePeerIdentifier { get; set; } = -1;

    /// <summary>
    /// The room's seventeen per-rule words — times, round counts and tickets — in
    /// the order the lobby's game-details reply states them: SNE time and rounds,
    /// CAP, RES, TDM with its ticket count, DM with its ticket count, BASE, BOMB
    /// and TSNE (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2), comma separated.
    /// <para>
    /// <b>It is where a round's length and its kill limit come from.</b> A round's
    /// rule names its own word in this bank, so a rotation that mixes rules plays
    /// each one for its own time instead of for one host-wide number — which is
    /// what the recorded rooms do, and what the client reads the round's length out
    /// of. The same bank is written to the host's settings row, so a client
    /// browsing the room and the host playing it are told one round length.
    /// </para>
    /// </summary>
    public string GameplayServerRuleTimers { get; set; } = DefaultRuleTimers;
}
