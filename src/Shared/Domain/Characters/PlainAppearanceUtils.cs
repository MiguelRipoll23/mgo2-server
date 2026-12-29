using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// The look of a character with nothing chosen: the "None" entry of every category that
/// has one, and the first piece of the three that have none (<c>docs/GEAR.md</c>).
/// </summary>
public static class PlainAppearanceUtils
{
    private const int NoHead = 28;
    private const int NoHands = 46;
    private const int NoChest = 68;
    private const int NoWaist = 86;
    private const int NoAccessory = 102;
    private const int TacticalJacket = 11;
    private const int FirstTrousers = 22;
    private const int FirstBoots = 57;

    /// <summary>Takes every piece and colour off an appearance, leaving gender, voice and pitch.</summary>
    /// <param name="appearance">Appearance to change.</param>
    public static void Apply(CharacterAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        appearance.Face = 0;
        appearance.FacePaint = 0;
        (appearance.Head, appearance.HeadColor) = (NoHead, 0);
        (appearance.Upper, appearance.UpperColor) = (TacticalJacket, 0);
        (appearance.Lower, appearance.LowerColor) = (FirstTrousers, 0);
        (appearance.Chest, appearance.ChestColor) = (NoChest, 0);
        (appearance.Waist, appearance.WaistColor) = (NoWaist, 0);
        (appearance.Hands, appearance.HandsColor) = (NoHands, 0);
        (appearance.Feet, appearance.FeetColor) = (FirstBoots, 0);
        (appearance.Accessory1, appearance.Accessory1Color) = (NoAccessory, 0);
        (appearance.Accessory2, appearance.Accessory2Color) = (NoAccessory, 0);
    }
}
