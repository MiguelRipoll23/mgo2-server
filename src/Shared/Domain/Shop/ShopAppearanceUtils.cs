using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>
/// Moves gear between the shop's slots and the fields of an appearance. The
/// encodings are those the custom client compares with to mark an item as worn
/// (<c>savemgo.dll</c>, <c>0x103e0360</c>).
/// </summary>
public static class ShopAppearanceUtils
{
    /// <summary>Head item that dresses a male character in the MSF outfit.</summary>
    private const int MaleOutfitHead = 145;

    /// <summary>Head item that dresses a female character in the MSF outfit.</summary>
    private const int FemaleOutfitHead = 144;

    /// <summary>The colour the outfits are listed with; there is only one.</summary>
    private const int OutfitColor = 1;

    /// <summary>
    /// The change that puts gear on, or null when the gear is not worn on the
    /// appearance.
    /// </summary>
    /// <param name="gear">Gear to put on.</param>
    public static Action<CharacterAppearance>? FindChange(ShopGear gear)
    {
        var (slot, color) = gear;
        if (ShopSlotUtils.IsVoice(slot))
        {
            return appearance => appearance.Voice = color;
        }

        if (ShopSlotUtils.IsFace(slot))
        {
            return appearance => appearance.Face = color - 1;
        }

        if (ShopSlotUtils.IsAccessory(slot))
        {
            return appearance => (appearance.Accessory1, appearance.Accessory1Color) = (slot, color);
        }

        return slot switch
        {
            >= 11 and <= 17 => appearance => (appearance.Upper, appearance.UpperColor) = (slot, color),
            22 => appearance => (appearance.Lower, appearance.LowerColor) = (slot, color),
            (>= 29 and <= 42) or 140 or 146 =>
                appearance => (appearance.Head, appearance.HeadColor) = (slot, color),
            >= 57 and <= 62 => appearance => (appearance.Feet, appearance.FeetColor) = (slot, color),
            (>= 69 and <= 80) or (>= 192 and <= 196) =>
                appearance => (appearance.Chest, appearance.ChestColor) = (slot, color),
            >= 87 and <= 97 => appearance => (appearance.Waist, appearance.WaistColor) = (slot, color),
            ShopSlotUtils.MaleOutfit =>
                appearance => (appearance.Head, appearance.HeadColor) = (MaleOutfitHead, 0),
            ShopSlotUtils.FemaleOutfit =>
                appearance => (appearance.Head, appearance.HeadColor) = (FemaleOutfitHead, 0),
            ShopSlotUtils.FacePaint => appearance => appearance.FacePaint = color,
            _ => null,
        };
    }

    /// <summary>Lists the gear an appearance has on, in the shop's slots, leaving out bare fields.</summary>
    /// <param name="appearance">Appearance to describe.</param>
    public static IEnumerable<ShopGear> DescribeWorn(CharacterAppearance appearance) =>
        DescribeEveryField(appearance).Where(gear => gear is not ({ GearSlot: 0 } or { GearSlot: ShopSlotUtils.FacePaint, Color: 0 }));

    private static IEnumerable<ShopGear> DescribeEveryField(CharacterAppearance appearance)
    {
        yield return appearance.Head switch
        {
            MaleOutfitHead => new ShopGear(ShopSlotUtils.MaleOutfit, OutfitColor),
            FemaleOutfitHead => new ShopGear(ShopSlotUtils.FemaleOutfit, OutfitColor),
            _ => new ShopGear(appearance.Head, appearance.HeadColor),
        };
        yield return new ShopGear(appearance.Upper, appearance.UpperColor);
        yield return new ShopGear(appearance.Lower, appearance.LowerColor);
        yield return new ShopGear(appearance.Chest, appearance.ChestColor);
        yield return new ShopGear(appearance.Waist, appearance.WaistColor);
        yield return new ShopGear(appearance.Feet, appearance.FeetColor);
        yield return new ShopGear(appearance.Accessory1, appearance.Accessory1Color);
        yield return new ShopGear(ShopSlotUtils.VoiceBase + appearance.Voice, appearance.Voice);
        yield return new ShopGear(ShopSlotUtils.FacePaint, appearance.FacePaint);

        var faceBase = appearance.Gender == ShopSlotUtils.MaleGender
            ? ShopSlotUtils.MaleFaceBase
            : ShopSlotUtils.FemaleFaceBase;
        yield return new ShopGear(faceBase + appearance.Face, appearance.Face + 1);
    }
}
