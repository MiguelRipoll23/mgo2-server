namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Sneaking: one player is Snake, on the third side, and takes the round by
/// collecting the room's count of dog tags; the two teams hunt him.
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
/// </remarks>
public sealed class SneakingRuleService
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

    /// <summary>Dog tags that win when the room states none: the stages' <c>-SneDogTagComplete 3</c>.</summary>
    public const int DefaultDogTags = 3;

    private byte? snake;
    private byte? published = 0xff;
    private byte? markTwo;
    private byte? publishedMarkTwo = 0xff;

    /// <summary>The Snake's slot while a Sneaking round plays, or <c>null</c>.</summary>
    public byte? Snake
    {
        get
        {
            return snake;
        }
    }

    /// <summary>
    /// Places the room's slots for the round's rule: in a Sneaking round, keeps the
    /// Snake still seated or names the lowest seated player once two are seated, and
    /// puts the Snake on side 2 with role 0, then does the same for Mk. II at twelve
    /// players with role 1; in any other round, names nobody.
    /// </summary>
    /// <param name="slots">The slots as the room's rows place them.</param>
    /// <param name="sneakingRound">Whether the room plays Sneaking now.</param>
    /// <param name="playerSlots">The slots held by players rather than bots.</param>
    /// <returns>The slots as the rule places them.</returns>
    public List<Rooms.LobbyTeamSlot> Apply(
        IReadOnlyList<Rooms.LobbyTeamSlot> slots,
        bool sneakingRound,
        IReadOnlyCollection<byte> playerSlots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(playerSlots);
        if (!sneakingRound)
        {
            snake = null;
            markTwo = null;
            return [.. slots];
        }

        if (snake is not { } current || !playerSlots.Contains(current))
        {
            snake = playerSlots.Count >= PlayersForSnake ? playerSlots.Min() : null;
        }

        // The check counts the players its sides hold, side 2 included.
        var seated = slots.Count(slot => slot.Team is >= 0 and <= SnakeTeam);
        if (markTwo is not { } second || second == snake || !playerSlots.Contains(second))
        {
            var others = playerSlots.Where(slot => slot != snake).ToList();
            markTwo = snake is not null && seated >= PlayersForMarkTwo && others.Count > 0 ? others.Min() : null;
        }

        return
        [
            .. slots.Select(slot =>
                slot.Slot == snake ? slot with { Team = SnakeTeam, Role = SnakeRole }
                : slot.Slot == markTwo ? slot with { Team = SnakeTeam, Role = MarkTwoRole }
                : slot),
        ];
    }

    /// <summary>The Snake's and Mk. II's bytes that changed since the last call, for the room.</summary>
    /// <returns>The state writes, empty when nothing changed.</returns>
    public List<RuleRecord> DrainChanges()
    {
        var records = new List<RuleRecord>(2);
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

        return records;
    }

    /// <summary>The Snake's and Mk. II's bytes as they stand, for a peer that came into the round late.</summary>
    /// <returns>The records.</returns>
    public List<RuleRecord> Restate()
    {
        published = snake;
        publishedMarkTwo = markTwo;
        return [Record(SnakeOffset, snake), Record(MarkTwoOffset, markTwo)];
    }

    private static RuleRecord Record(int offset, byte? slot) =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(offset, slot ?? RuleObjectiveUtils.HolderNobody));
}
