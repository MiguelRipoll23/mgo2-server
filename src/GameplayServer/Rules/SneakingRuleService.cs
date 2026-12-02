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
/// **[I]** the order of placement: the host places players as they enter, and this
/// host picks the lowest seated player slot whenever the room is read with no Snake
/// seated — which is how every team array of the round, the opening run's
/// included, carries the same Snake. **[U]**
/// the second sneaker (role 1, write offset 49) the image adds at twelve players
/// behind a flag that is not read; it is not seated here.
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

    /// <summary>Dog tags that win when the room states none: the stages' <c>-SneDogTagComplete 3</c>.</summary>
    public const int DefaultDogTags = 3;

    private readonly Lock gate = new();
    private byte? snake;
    private byte? published = 0xff;

    /// <summary>The Snake's slot while a Sneaking round plays, or <c>null</c>.</summary>
    public byte? Snake
    {
        get
        {
            lock (gate)
            {
                return snake;
            }
        }
    }

    /// <summary>
    /// Places the room's slots for the round's rule: in a Sneaking round, keeps the
    /// Snake still seated or names the lowest seated player once two are seated, and
    /// puts the Snake on side 2 with role 0; in any other round, names nobody.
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
        lock (gate)
        {
            if (!sneakingRound)
            {
                snake = null;
                return [.. slots];
            }

            if (snake is not { } current || !playerSlots.Contains(current))
            {
                snake = playerSlots.Count >= PlayersForSnake ? playerSlots.Min() : null;
            }

            return
            [
                .. slots.Select(slot => slot.Slot == snake ? slot with { Team = SnakeTeam, Role = SnakeRole } : slot),
            ];
        }
    }

    /// <summary>The Snake's byte when it changed since the last call, for the room.</summary>
    /// <returns>The state write, or <c>null</c> when nothing changed.</returns>
    public RuleRecord? DrainChange()
    {
        lock (gate)
        {
            if (published == snake)
            {
                return null;
            }

            published = snake;
            return Record();
        }
    }

    /// <summary>The Snake's byte as it stands, for a peer that came into the round late.</summary>
    /// <returns>The record.</returns>
    public RuleRecord Restate()
    {
        lock (gate)
        {
            published = snake;
            return Record();
        }
    }

    private RuleRecord Record() =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(SnakeOffset, snake ?? RuleObjectiveUtils.HolderNobody));
}
