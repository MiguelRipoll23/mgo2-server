namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The hacked SOP links: which link hacked each one, whose hack it was and when it ends.
/// </summary>
/// <remarks>
/// The hack half of the game's own link manager, keyed by the hacked link
/// (<c>SopLink_HackLinkOf</c>, ELF <c>0x819D90</c>, and the upkeep in
/// <c>SopLink_HostTick</c>, <c>0x81A028</c>). A link holds one hack at a time. The owner
/// (<see cref="SopLinkService"/>) guards it with its own lock.
/// </remarks>
internal sealed class SopHackTable
{
    private readonly record struct Hack(byte HackerLink, byte HackerSlot, long EndsAt);

    private readonly SortedDictionary<byte, Hack> hacks = [];

    /// <summary>Hacks a link, or renews the hack its hacker already holds on it.</summary>
    /// <param name="hackedLink">The victim's link.</param>
    /// <param name="hackerLink">The hacker's link.</param>
    /// <param name="hackerSlot">The hacker's slot.</param>
    /// <param name="endsAt">When the hack runs out.</param>
    /// <returns>
    /// <c>true</c> for a new hack. A link another link has hacked stays that link's, and a
    /// renewed hack is not a new one.
    /// </returns>
    public bool TryAdd(byte hackedLink, byte hackerLink, byte hackerSlot, long endsAt)
    {
        var isHacked = hacks.TryGetValue(hackedLink, out var held);
        if (isHacked && held.HackerLink != hackerLink)
        {
            return false;
        }

        hacks[hackedLink] = new Hack(hackerLink, hackerSlot, endsAt);
        return !isHacked;
    }

    /// <summary>Carries the hacks by and on a link over to the number that replaces it.</summary>
    /// <param name="from">The number the link had.</param>
    /// <param name="to">The number it has now.</param>
    public void Move(byte from, byte to)
    {
        if (from == to)
        {
            return;
        }

        foreach (var (link, hack) in hacks.Where(entry => entry.Value.HackerLink == from).ToList())
        {
            hacks[link] = hack with { HackerLink = to };
        }

        if (hacks.Remove(from, out var moved))
        {
            hacks[to] = moved;
        }
    }

    /// <summary>Ends every hack a player made, because the player left or spawned again.</summary>
    /// <param name="slot">The player's slot.</param>
    public void RemoveBy(byte slot) => RemoveWhere((_, hack) => hack.HackerSlot == slot);

    /// <summary>Ends the hacks that ran out, or whose links nobody holds any more.</summary>
    /// <param name="links">Each slot's link, indexed by slot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void Expire(byte[] links, long now) => RemoveWhere((link, hack) =>
        now >= hack.EndsAt || !links.Contains(link) || !links.Contains(hack.HackerLink));

    /// <summary>Ends every hack.</summary>
    public void Clear() => hacks.Clear();

    /// <summary>The hacks as their record carries them, by ascending hacked link.</summary>
    /// <returns>The hacked link, the hacker's link and the hacker's slot of each.</returns>
    public IEnumerable<(byte HackedLink, byte HackerLink, byte HackerSlot)> Entries() =>
        hacks.Select(entry => (entry.Key, entry.Value.HackerLink, entry.Value.HackerSlot));

    private void RemoveWhere(Func<byte, Hack, bool> isOver)
    {
        foreach (var link in hacks.Where(entry => isOver(entry.Key, entry.Value)).Select(entry => entry.Key).ToList())
        {
            hacks.Remove(link);
        }
    }
}
