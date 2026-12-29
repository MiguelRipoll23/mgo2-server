using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Mgo2Server.Shared.Persistence.Entities;

/// <summary>
/// A gear slot of the reward shop: one piece of gear, one weapon or one special
/// offer, whose colours are the items sold for it.
/// </summary>
[Table("shop_slots")]
public sealed class ShopSlot
{
    /// <summary>Identifier the custom client knows the slot by.</summary>
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    [Column("gear_slot")]
    public int GearSlot { get; set; }

    /// <summary>Name shown for the slot.</summary>
    [Column("name")]
    [MaxLength(64)]
    public required string Name { get; set; }

    /// <summary>Description shown for the slot.</summary>
    [Column("info")]
    [MaxLength(512)]
    public required string Info { get; set; }
}

/// <summary>An item of the reward shop: one colour of one gear slot.</summary>
[Table("shop_items")]
public sealed class ShopItem
{
    /// <summary>Identifier the custom client buys the item by.</summary>
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    [Column("id")]
    public int Identifier { get; set; }

    /// <summary>
    /// Slot the item belongs to. Not a foreign key, because the catalogue sells
    /// items for a slot it does not describe.
    /// </summary>
    [Column("gear_slot")]
    public int GearSlot { get; set; }

    /// <summary>Colour index of the item within its slot.</summary>
    [Column("color")]
    public int Color { get; set; }

    /// <summary>Name shown for the item.</summary>
    [Column("name")]
    [MaxLength(64)]
    public required string Name { get; set; }

    /// <summary>Description shown for the item.</summary>
    [Column("info")]
    [MaxLength(512)]
    public required string Info { get; set; }

    /// <summary>Icon the item is drawn with.</summary>
    [Column("icon")]
    public int Icon { get; set; }

    /// <summary>Price in reward points.</summary>
    [Column("cost")]
    public int Cost { get; set; }
}
