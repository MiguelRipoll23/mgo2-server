namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Hands out every bot's name, and is the only place a name is made.
/// </summary>
/// <remarks>
/// <para>
/// <b>A name is the lowest number no active bot holds.</b> A seat a bot gave up is
/// filled by the name it had: when a player takes <c>BOT-15</c>'s seat and later
/// leaves, the bot that fills it is <c>BOT-15</c> again and not <c>BOT-16</c>. A
/// client that still shows the old bot is told it is gone before the new one is
/// named (<see cref="Rooms.BotSeatAnnouncementService"/>), so a reused name never
/// meets its predecessor. A room that empties starts over at one.
/// </para>
/// <para>
/// <b>The names are <c>BOT-01</c> to <c>BOT-16</c> and nothing past them.</b> A
/// room seats at most sixteen joiners beside its host, so sixteen names cover any
/// population, and the same sixteen characters are reused by every match: a bot's
/// character is a row created once per name (<see cref="BotCharacterService"/>),
/// and the client does not mind one character standing in more than one room.
/// </para>
/// <para>
/// <b>A name is never handed out twice in a room.</b> <see cref="TryAllocate"/>
/// skips every active name and returns nothing once all sixteen are held, and
/// <see cref="Retain"/> lets the population drop a name no seated bot holds, so a
/// leaked name is reused rather than pushing the sequence past sixteen.
/// </para>
/// <para>
/// The mechanism is centralized here rather than in a controller so that no bot
/// can be created without passing through it: <see cref="BotPopulationService"/>
/// is the only caller, and it allocates before it registers anything.
/// </para>
/// </remarks>
public sealed class BotIdentityService
{
    /// <summary>Prefix every bot name starts with.</summary>
    public const string NamePrefix = "BOT-";

    /// <summary>The highest bot number handed out: the names are BOT-01 to BOT-16.</summary>
    public const int MaximumNumber = 16;

    private readonly Lock gate = new();
    private readonly HashSet<string> activeNames = [];

    /// <summary>
    /// Names of the bots that currently hold one, in no order.
    /// </summary>
    public IReadOnlyList<string> ActiveNames
    {
        get
        {
            lock (gate)
            {
                return [.. activeNames];
            }
        }
    }

    /// <summary>How many names are handed out and not yet released.</summary>
    public int ActiveCount
    {
        get
        {
            lock (gate)
            {
                return activeNames.Count;
            }
        }
    }

    /// <summary>
    /// The next identity, as <c>BOT-</c> and the lowest free number.
    /// </summary>
    /// <returns>A name no active bot holds, or <c>null</c> when all sixteen are held.</returns>
    public BotIdentity? TryAllocate()
    {
        lock (gate)
        {
            for (var number = 1; number <= MaximumNumber; number++)
            {
                var name = NameForNumber(number);
                if (activeNames.Add(name))
                {
                    return new BotIdentity(name, number);
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Releases every name no seated bot holds, so a name a path failed to hand
    /// back is reused rather than pushing the next bot past <see cref="MaximumNumber"/>.
    /// </summary>
    /// <param name="seatedNames">Names of the bots the room seats now.</param>
    public void Retain(IEnumerable<string> seatedNames)
    {
        ArgumentNullException.ThrowIfNull(seatedNames);
        var seated = seatedNames.ToHashSet(StringComparer.Ordinal);
        lock (gate)
        {
            activeNames.RemoveWhere(name => !seated.Contains(name));
        }
    }

    /// <summary>Starts the name sequence over for a room that has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            activeNames.Clear();
        }
    }

    /// <summary>
    /// Releases a bot's name when the bot leaves.
    /// </summary>
    /// <param name="name">Name the bot held.</param>
    /// <returns><c>true</c> when the name was active.</returns>
    public bool Release(string name)
    {
        lock (gate)
        {
            return activeNames.Remove(name);
        }
    }

    /// <summary>Whether a name is one this service's format produces.</summary>
    /// <param name="name">Name to test.</param>
    /// <returns>
    /// <c>true</c> for <c>BOT-</c> followed by a positive whole number written to
    /// at least two digits: <c>BOT-01</c>, <c>BOT-42</c>, <c>BOT-100</c>.
    /// </returns>
    public static bool IsBotName(string? name)
    {
        if (name is null || !name.StartsWith(NamePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var digits = name[NamePrefix.Length..];
        return digits.Length >= 2
            && (digits.Length == 2 || digits[0] != '0')
            && int.TryParse(digits, out var number)
            && number > 0;
    }

    /// <summary>The name a sequence number is written as, zero-padded to two digits.</summary>
    /// <param name="number">Sequence number, counting from one.</param>
    /// <returns>The bot name.</returns>
    public static string NameForNumber(int number) => $"{NamePrefix}{number:00}";
}
