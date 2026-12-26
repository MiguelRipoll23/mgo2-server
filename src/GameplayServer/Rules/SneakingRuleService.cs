namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Sneaking: one player is Snake, on the third side, and takes the round by
/// collecting the stage's count of dog tags; the two teams hunt him, and take it by
/// defeating him as often as the room asks (<c>SneakingRuleService.Defeats.cs</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Who is Snake is the host's to say.</b> The host's team placement
/// (<c>P2P_HostPlacePlayer</c>, ELF <c>0x7A3728</c>) runs Sneaking's check
/// (<c>Sneaking_AssignSnake</c>, <c>0x7A9038</c>) for every player it places: the
/// player named in the supervisor's Snake byte keeps raw side <c>2</c> and role
/// <c>0</c>; with no Snake named and two or more players in the room, the player
/// being placed becomes Snake. The side and the role go out in the two per-slot
/// tables (<c>0x85</c>, <c>0x86</c>), and the byte is state write offset
/// <c>46</c> (supervisor <c>+0x7a</c>, <c>0x18</c> for nobody at the supervisor's
/// construction). The client places the Snake player with the stage's
/// <c>-sne_init</c>/<c>-sna_resx</c> resources from that role.
/// </para>
/// <para>
/// <b>Mk. II is the second sneaker.</b> The same check names a second player on side
/// <c>2</c> with role <c>1</c>, the Metal Gear Mk. II (lobby text: with many players
/// "one player becomes Mk.II and can support Snake"). Its byte is state write offset
/// <c>49</c> (supervisor <c>+0x7d</c>). The check names one once the sides hold
/// twelve or more players, unless the room's character cap less the host's own
/// unseated seat is under nine (<c>0x747E28</c>); this server writes a cap of at
/// least seventeen, so only the count decides. A Mk. II named keeps the role while
/// seated, and the Snake is never Mk. II.
/// </para>
/// <para>
/// **[I]** the order of placement: the host places players as they enter, and this
/// host picks the lowest seated player slot whenever the room is read with no Snake
/// seated — which is how every team array of the round, the opening run's
/// included, carries the same Snake. Mk. II is the lowest seated player after him.
/// </para>
/// <para>
/// <b>A bot is never Mk. II.</b> The robot is an actor of its own and not a soldier with
/// another model: record kind <c>05</c> builds it (<c>0x81F4F8</c>), and it takes its
/// position, damage and state on its own channels, <c>0x240</c> to <c>0x249</c>
/// (<c>0x8DB4D8</c>). A bot here is a simulated soldier and writes a soldier's records, so
/// a room whose only players besides the Snake are bots has no Mk. II.
/// </para>
/// <para>
/// <b>Mk. II is named before a round's bodies are written.</b> The game's host names the
/// player it is placing, who has no body yet. A player named later in the round would
/// already be standing in the map as a soldier.
/// </para>
/// </remarks>
public sealed partial class SneakingRuleService
{
    /// <summary>Write offset of the Snake's slot.</summary>
    public const int SnakeOffset = 46;

    /// <summary>Raw side the Snake plays on, orange.</summary>
    public const short SnakeTeam = 2;

    /// <summary>Role byte the Snake carries in the role table.</summary>
    public const byte SnakeRole = 0;

    /// <summary>Players a room needs before one of them is made Snake.</summary>
    public const int PlayersForSnake = 2;

    /// <summary>Write offset of Mk. II's slot.</summary>
    public const int MarkTwoOffset = 49;

    /// <summary>Role byte Mk. II carries in the role table.</summary>
    public const byte MarkTwoRole = 1;

    /// <summary>Players on the sides before one of them is made Mk. II.</summary>
    public const int PlayersForMarkTwo = 12;

    /// <summary>Dog tags that win the round: the stages' <c>-SneDogTagComplete 3</c>.</summary>
    public const int StageDogTags = 3;

    private byte? snake;
    private byte? published = 0xff;
    private byte? markTwo;
    private byte? publishedMarkTwo = 0xff;
    private int? namedForRound;

    /// <summary>The Snake's slot while a Sneaking round plays, or <c>null</c>.</summary>
    public byte? Snake
    {
        get
        {
            return snake;
        }
    }

    /// <summary>The Mk. II's slot while a Sneaking round plays, or <c>null</c>.</summary>
    public byte? MarkTwo => markTwo;

    /// <summary>
    /// Places the room's slots for the round's rule: in a Sneaking round, keeps the
    /// Snake still seated or names the lowest seated player once two seats are held, and
    /// puts the Snake on side 2 with role 0, then does the same for Mk. II at twelve
    /// players with role 1; in any other round, names nobody.
    /// </summary>
    /// <remarks>
    /// The check counts every member its sides hold, and a bot is one of them, so a
    /// lone player with bots is Snake. The Snake and Mk. II are always players, never
    /// bots. Spectators neither count nor hold a role.
    /// </remarks>
    /// <param name="slots">The slots as the room's rows place them.</param>
    /// <param name="sneakingRound">Whether the room plays Sneaking now.</param>
    /// <param name="playerSlots">The slots held by players rather than bots.</param>
    /// <param name="openRound">
    /// The number of the round being played, or <c>null</c> between rounds. An open round
    /// names a Mk. II on its first read only, which comes before its bodies are written.
    /// </param>
    /// <returns>The slots as the rule places them.</returns>
    public List<Rooms.LobbyTeamSlot> Apply(
        IReadOnlyList<Rooms.LobbyTeamSlot> slots,
        bool sneakingRound,
        IReadOnlyCollection<byte> playerSlots,
        int? openRound)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(playerSlots);
        var canName = openRound is null || openRound != namedForRound;
        namedForRound = openRound;
        if (!sneakingRound)
        {
            snake = null;
            markTwo = null;
            return [.. slots];
        }

        var seated = slots.Where(slot => !slot.IsSpectator).Select(slot => slot.Slot).ToHashSet();
        var players = playerSlots.Where(seated.Contains).ToList();
        if (snake is not { } current || !players.Contains(current))
        {
            snake = players.Count > 0 && seated.Count >= PlayersForSnake
                ? players.OrderBy(slot => slot == markTwo).ThenBy(slot => slot).First()
                : null;
        }

        if (snake is null)
        {
            markTwo = null;
        }
        else if (markTwo is not { } second || second == snake || !players.Contains(second))
        {
            markTwo = canName && seated.Count >= PlayersForMarkTwo
                ? players
                    .Where(slot => slot != snake)
                    .Order()
                    .Select(slot => (byte?)slot)
                    .FirstOrDefault()
                : null;
        }

        return
        [
            .. slots.Select(slot =>
                slot.Slot == snake ? slot with { Team = SnakeTeam, Role = SnakeRole }
                : slot.Slot == markTwo ? slot with { Team = SnakeTeam, Role = MarkTwoRole }
                : slot),
        ];
    }

    /// <summary>
    /// Forgets the Snake and Mk. II, because the room has emptied: their slots go to
    /// other players and bots, who would otherwise inherit the roles.
    /// </summary>
    public void Reset()
    {
        snake = null;
        markTwo = null;
        published = 0xff;
        publishedMarkTwo = 0xff;
        namedForRound = null;
        ClearDefeats();
    }

    /// <summary>Whether a slot is Snake's or Mk. II's, who enter at points of their own.</summary>
    /// <param name="slot">The slot as the rule placed it, or <c>null</c>.</param>
    /// <returns><c>true</c> for the third side's two roles.</returns>
    public static bool IsSneaker(Rooms.LobbyTeamSlot? slot) =>
        slot is { Team: SnakeTeam, Role: SnakeRole or MarkTwoRole };

    /// <summary>Whether a slot is the Snake's.</summary>
    /// <param name="slot">The slot as the rule placed it, or <c>null</c>.</param>
    /// <returns><c>true</c> for the third side's role <c>0</c>.</returns>
    public static bool IsSnake(Rooms.LobbyTeamSlot? slot) =>
        slot is { Team: SnakeTeam, Role: SnakeRole };

    /// <summary>Whether a slot is Metal Gear Mk. II's, whose body is a robot.</summary>
    /// <param name="slot">The slot as the rule placed it, or <c>null</c>.</param>
    /// <returns><c>true</c> for the third side's role <c>1</c>.</returns>
    public static bool IsMarkTwo(Rooms.LobbyTeamSlot? slot) =>
        slot is { Team: SnakeTeam, Role: MarkTwoRole };

    /// <summary>The rule's state bytes that changed since the last call, for the room.</summary>
    /// <returns>The state writes, empty when nothing changed.</returns>
    public List<RuleRecord> DrainChanges()
    {
        var records = new List<RuleRecord>();
        if (published != snake)
        {
            published = snake;
            records.Add(Record(SnakeOffset, snake));
        }

        if (publishedMarkTwo != markTwo)
        {
            publishedMarkTwo = markTwo;
            records.Add(Record(MarkTwoOffset, markTwo));
        }

        if (defeatsChanged)
        {
            defeatsChanged = false;
            records.AddRange(DefeatRecords());
        }

        return records;
    }

    /// <summary>The rule's state bytes as they stand, for a peer that came into the round late.</summary>
    /// <returns>The records.</returns>
    public List<RuleRecord> Restate()
    {
        published = snake;
        publishedMarkTwo = markTwo;
        return [Record(SnakeOffset, snake), Record(MarkTwoOffset, markTwo), .. DefeatRecords()];
    }

    private static RuleRecord Record(int offset, byte? slot) =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(offset, slot ?? RuleObjectiveUtils.HolderNobody));
}
