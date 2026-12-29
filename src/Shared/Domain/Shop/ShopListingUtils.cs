using System.Text;
using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>
/// Writes the shop as the single table the PlayStation 3 plugin (<c>plugin.sprx</c>)
/// reads, which is also what runs in RPCS3. All integers are big-endian:
/// <list type="number">
/// <item>header, 16 bytes: version (8 bits), padding (8), slot, item, name and price
/// counts (16 each), padding (16), reward points (32);</item>
/// <item>prices, 32 bits each;</item>
/// <item>items, 32 bits each: colour (8), price index (8), two unused bits, worn, owned,
/// name index (12);</item>
/// <item>slots, 12 bytes each, ascending: slot, first item, item count, name offset,
/// description offset, padding (16 each);</item>
/// <item>name offsets, 16 bits each;</item>
/// <item>item identifiers, 16 bits each;</item>
/// <item>the text the offsets point into, each entry ending in a zero byte.</item>
/// </list>
/// The plugin refuses the whole table when a count, an index or the final zero is wrong.
/// </summary>
public static class ShopListingUtils
{
    /// <summary>Bytes the plugin sets aside for the table; anything past them is cut off.</summary>
    public const int MaximumLength = 0xC000;

    private const int Version = 1;
    private const int OwnedFlag = 0x1000;
    private const int WornFlag = 0x2000;
    private const int MaximumPrices = 0x100;
    private const int MaximumNames = 0x1000;

    /// <summary>Encodes the shop for one character.</summary>
    /// <param name="catalogue">Slots and items of the shop.</param>
    /// <param name="inventory">What the account owns and has left to spend.</param>
    /// <param name="characterIdentifier">
    /// Character whose gear is marked as worn. Nothing is marked when the account has no
    /// such character.
    /// </param>
    public static byte[] Encode(ShopCatalogue catalogue, ShopInventory inventory, int characterIdentifier)
    {
        var owned = inventory.Owned.ToHashSet();
        var worn = inventory.Characters
            .FirstOrDefault(character => character.Identifier == characterIdentifier)?.Worn.ToHashSet() ?? [];

        // The plugin offers every item it is given at the price it is given, so what is
        // not sold is left out unless the account has it.
        var groups = catalogue.Items
            .Where(item => ShopSlotUtils.IsForSale(item) || owned.Contains(Describe(item)))
            .GroupBy(item => item.GearSlot)
            .OrderBy(group => group.Key)
            .ToList();
        var items = groups.SelectMany(group => group).ToList();
        var prices = items.Select(item => item.Cost).Distinct().Order().ToList();
        var names = items.Select(item => item.Name).Distinct().ToList();
        if (prices.Count > MaximumPrices || names.Count > MaximumNames)
        {
            throw new InvalidOperationException("The shop has more prices or names than the plugin can index");
        }

        var priceIndexes = Index(prices);
        var nameIndexes = Index(names);
        var slots = catalogue.Slots.ToDictionary(slot => slot.GearSlot);
        var text = new TextTable();

        var writer = new PacketWriter()
            .WriteUInt8(Version)
            .WritePadding(1)
            .WriteUInt16(groups.Count)
            .WriteUInt16(items.Count)
            .WriteUInt16(names.Count)
            .WriteUInt16(prices.Count)
            .WritePadding(2)
            .WriteInt32(inventory.RewardPoints);

        foreach (var price in prices)
        {
            writer.WriteInt32(price);
        }

        foreach (var item in items)
        {
            var gear = Describe(item);
            writer
                .WriteUInt8(item.Color)
                .WriteUInt8(priceIndexes[item.Cost])
                .WriteUInt16(
                    nameIndexes[item.Name]
                    | (owned.Contains(gear) ? OwnedFlag : 0)
                    | (worn.Contains(gear) ? WornFlag : 0));
        }

        var first = 0;
        foreach (var group in groups)
        {
            // A slot the catalogue does not describe has no name, which the plugin draws as dashes.
            var slot = slots.GetValueOrDefault(group.Key);
            var count = group.Count();
            writer
                .WriteUInt16(group.Key)
                .WriteUInt16(first)
                .WriteUInt16(count)
                .WriteUInt16(text.Add(slot?.Name ?? string.Empty))
                .WriteUInt16(text.Add(slot?.Info ?? string.Empty))
                .WritePadding(2);
            first += count;
        }

        foreach (var name in names)
        {
            writer.WriteUInt16(text.Add(name));
        }

        foreach (var item in items)
        {
            writer.WriteUInt16(item.Identifier);
        }

        var listing = writer.WriteBytes(text.Build()).Build();
        return listing.Length <= MaximumLength
            ? listing
            : throw new InvalidOperationException($"The shop takes {listing.Length} bytes, more than the plugin reads");
    }

    private static ShopGear Describe(ShopItem item) => new(item.GearSlot, item.Color);

    private static Dictionary<T, int> Index<T>(IEnumerable<T> values)
        where T : notnull =>
        values.Select((value, index) => (value, index)).ToDictionary(entry => entry.value, entry => entry.index);

    /// <summary>Text of the table, where equal entries share one offset.</summary>
    private sealed class TextTable
    {
        private readonly PacketWriter writer = new();
        private readonly Dictionary<string, int> offsets = [];

        /// <summary>Adds an entry and returns its offset.</summary>
        /// <param name="value">Text to add.</param>
        public int Add(string value)
        {
            if (!offsets.TryGetValue(value, out var offset))
            {
                offset = writer.Size;
                offsets.Add(value, offset);
                writer.WriteBytes(Encoding.UTF8.GetBytes(value)).WritePadding(1);
            }

            return offset;
        }

        /// <summary>Returns the text, which ends in a zero byte even when nothing was added.</summary>
        public byte[] Build() => writer.Size == 0 ? [0] : writer.Build();
    }
}
