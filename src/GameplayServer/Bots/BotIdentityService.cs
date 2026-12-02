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
/// <b>The number is a wire byte, so the sequence stops at 255.</b> A bot's roster
/// entry carries its number at <c>0x04</c>, <c>0x05</c>, <c>0x07</c> and in the low
/// byte of its character id, and a number past <c>0xff</c> would truncate into
/// those bytes — the entry would key on a bot it is not.
/// </para>
/// <para>
/// <b>Uniqueness is still checked rather than assumed.</b> <see cref="Allocate"/>
/// refuses a name that is active, which can only happen if a caller hands a name
/// back wrongly, and that refusal is a bug made visible instead of a duplicate
/// bot on the wire.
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
    /// The next identity, as <c>BOT-</c> and the next number.
    /// </summary>
    /// <returns>A name no active bot holds.</returns>
    /// <exception cref="InvalidOperationException">The next name is somehow active.</exception>
    public BotIdentity Allocate()
    {
        lock (gate)
        {
            var number = NextFreeNumber();
            var name = NameForNumber(number);
            if (!activeNames.Add(name))
            {
                throw new InvalidOperationException(
                    $"The bot name '{name}' is already active; a name is handed out once.");
            }

            return new BotIdentity(name, number);
        }
    }

    /// <summary>
    /// The number the next bot takes: the lowest no active bot holds.
    /// </summary>
    /// <returns>A number from 1 to 255 that no active bot's name carries.</returns>
    /// <exception cref="InvalidOperationException">Every number of the byte is held.</exception>
    private int NextFreeNumber()
    {
        for (var number = 1; number <= byte.MaxValue; number++)
        {
            if (!activeNames.Contains(NameForNumber(number)))
            {
                return number;
            }
        }

        throw new InvalidOperationException(
            "Every bot number the roster entry can carry is held by an active bot.");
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
