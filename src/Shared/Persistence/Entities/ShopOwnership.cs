using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Mgo2Server.Shared.Persistence.Entities;

/// <summary>An item an account has bought. Every character of the account may wear it.</summary>
[Table("shop_purchases")]
public sealed class ShopPurchase
{
    /// <summary>Row identifier.</summary>
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("id")]
    public int Identifier { get; set; }

    /// <summary>Account that owns the item.</summary>
    [Column("account_id")]
    public int AccountIdentifier { get; set; }

    /// <summary>Item that was bought.</summary>
    [Column("item_id")]
    public int ItemIdentifier { get; set; }

    /// <summary>Reward points paid, which a later price change does not alter.</summary>
    [Column("cost")]
    public int Cost { get; set; }

    /// <summary>Moment the item was bought.</summary>
    [Column("purchased_at")]
    public DateTimeOffset PurchasedAt { get; set; }

    /// <summary>Account that owns the item.</summary>
    [ForeignKey(nameof(AccountIdentifier))]
    public Account? Account { get; set; }

    /// <summary>Item that was bought.</summary>
    [ForeignKey(nameof(ItemIdentifier))]
    public ShopItem? Item { get; set; }
}

/// <summary>
/// A payment for a service done to one character, a gender change, which an account may
/// buy as often as it likes and never owns.
/// </summary>
[Table("shop_service_payments")]
public sealed class ShopServicePayment
{
    /// <summary>Row identifier.</summary>
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    [Column("id")]
    public int Identifier { get; set; }

    /// <summary>Account that paid.</summary>
    [Column("account_id")]
    public int AccountIdentifier { get; set; }

    /// <summary>Character the service was done to, or null once its row is gone.</summary>
    [Column("character_id")]
    public int? CharacterIdentifier { get; set; }

    /// <summary>Item that lists the service.</summary>
    [Column("item_id")]
    public int ItemIdentifier { get; set; }

    /// <summary>Reward points paid, which a later price change does not alter.</summary>
    [Column("cost")]
    public int Cost { get; set; }

    /// <summary>Moment the service was paid.</summary>
    [Column("paid_at")]
    public DateTimeOffset PaidAt { get; set; }

    /// <summary>Account that paid.</summary>
    [ForeignKey(nameof(AccountIdentifier))]
    public Account? Account { get; set; }

    /// <summary>Character the service was done to.</summary>
    [ForeignKey(nameof(CharacterIdentifier))]
    public Character? Character { get; set; }

    /// <summary>Item that lists the service.</summary>
    [ForeignKey(nameof(ItemIdentifier))]
    public ShopItem? Item { get; set; }
}

/// <summary>
/// A weapon or cardboard box skin a character has on. The rest of what the shop
/// sells is worn on the character's appearance, which has no field for these.
/// </summary>
[Table("character_shop_skins")]
public sealed class CharacterShopSkin
{
    /// <summary>Character wearing the skin.</summary>
    [Column("character_id")]
    public int CharacterIdentifier { get; set; }

    /// <summary>Position of the skinned model in the client's table of thirty-two.</summary>
    [Column("skin_index")]
    public int SkinIndex { get; set; }

    /// <summary>Item the skin comes from.</summary>
    [Column("item_id")]
    public int ItemIdentifier { get; set; }

    /// <summary>Character wearing the skin.</summary>
    [ForeignKey(nameof(CharacterIdentifier))]
    public Character? Character { get; set; }

    /// <summary>Item the skin comes from.</summary>
    [ForeignKey(nameof(ItemIdentifier))]
    public ShopItem? Item { get; set; }
}
