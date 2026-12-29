using System.Collections.Frozen;
using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>
/// What each gear slot of the shop is. The numbers are the custom client's own:
/// below 256 a slot is the game's item identifier, and above it every range is an
/// invention of the custom build (<c>savemgo.dll</c>, <c>0x103e0120</c>).
/// </summary>
public static class ShopSlotUtils
{
    /// <summary>Gender index of a male character.</summary>
    public const int MaleGender = 0;

    /// <summary>Gender index of a female character.</summary>
    public const int FemaleGender = 1;

    /// <summary>Price the catalogue gives an item that is shown but not sold.</summary>
    public const int NotForSaleCost = 9_999_999;

    /// <summary>Voices: the slot is this plus the voice index, which is also the colour.</summary>
    public const int VoiceBase = 1000;

    /// <summary>Male faces: the slot is this plus the face index.</summary>
    public const int MaleFaceBase = 2000;

    /// <summary>Female faces: the slot is this plus the face index.</summary>
    public const int FemaleFaceBase = 2010;

    /// <summary>Change to a male character: the slot is this plus the gender index.</summary>
    public const int GenderChangeBase = 3000;

    /// <summary>One more character on the account.</summary>
    public const int CharacterSlot = 4000;

    /// <summary>MSF outfit for a male character.</summary>
    public const int MaleOutfit = 5000;

    /// <summary>MSF outfit for a female character.</summary>
    public const int FemaleOutfit = 5001;

    /// <summary>Love Box, a cardboard box skin.</summary>
    public const int LoveBox = 5002;

    /// <summary>Tank Box, a cardboard box skin.</summary>
    public const int TankBox = 5003;

    /// <summary>Face paint: the colour is the face paint index.</summary>
    public const int FacePaint = 6000;

    private const int FirstVoice = 1007;
    private const int LastVoice = 1024;
    private const int LastMaleVoice = 15;
    private const int LastFace = 2017;
    private const int LastGenderChange = GenderChangeBase + FemaleGender;
    private const int VoicesPerGender = 9;
    private const int FirstAccessory = 245;
    private const int LastAccessory = 250;
    private const int FemaleFacePaint = 32;

    /// <summary>Position of the cardboard box in the client's skin table.</summary>
    private const int BoxSkinIndex = 24;

    /// <summary>
    /// Position of each weapon in the client's skin table, which has thirty-two
    /// entries. Read from the client's own slot records (<c>savemgo.dll</c>,
    /// <c>0x10323020</c>).
    /// </summary>
    private static readonly FrozenDictionary<int, int> WeaponSkinIndexes = new Dictionary<int, int>
    {
        [7002] = 0, [7003] = 1, [7004] = 2, [7007] = 3, [7008] = 4, [7015] = 5,
        [7018] = 6, [7020] = 7, [7023] = 9, [7024] = 10, [7025] = 11, [7026] = 12,
        [7030] = 13, [7031] = 14, [7035] = 15, [7037] = 16, [7038] = 17, [7039] = 18,
        [7041] = 19, [7042] = 20, [7043] = 21, [7044] = 22,
    }.ToFrozenDictionary();

    /// <summary>Whether a slot holds a voice.</summary>
    /// <param name="gearSlot">Slot to test.</param>
    public static bool IsVoice(int gearSlot) => gearSlot is >= FirstVoice and <= LastVoice;

    /// <summary>Whether a slot holds a face.</summary>
    /// <param name="gearSlot">Slot to test.</param>
    public static bool IsFace(int gearSlot) => gearSlot is >= MaleFaceBase and <= LastFace;

    /// <summary>Whether a slot is worn as an accessory.</summary>
    /// <param name="gearSlot">Slot to test.</param>
    public static bool IsAccessory(int gearSlot) => gearSlot is >= FirstAccessory and <= LastAccessory;

    /// <summary>
    /// Whether an item can be bought and owned. A gender change cannot: it is a service
    /// done to one character, sold by its own request
    /// (<see cref="ShopPurchaseService.ChangeGenderAsync"/>).
    /// </summary>
    /// <param name="item">Item to test.</param>
    public static bool IsForSale(ShopItem item) =>
        HasPrice(item) && item.GearSlot is not (>= GenderChangeBase and <= LastGenderChange);

    /// <summary>Whether an item has a price somebody can pay.</summary>
    /// <param name="item">Item to test.</param>
    public static bool HasPrice(ShopItem item) => item.Cost is > 0 and < NotForSaleCost;

    /// <summary>
    /// The voice of the other gender that matches one: types A to H answer each other,
    /// and Kojima answers Yumi Kikuchi.
    /// </summary>
    /// <param name="voice">Voice index the character has.</param>
    /// <param name="gender">Gender index the voice is for.</param>
    public static int FindMatchingVoice(int voice, int gender)
    {
        const int firstVoice = FirstVoice - VoiceBase;
        var type = voice is >= firstVoice and <= LastVoice - VoiceBase ? (voice - firstVoice) % VoicesPerGender : 0;
        return firstVoice + gender * VoicesPerGender + type;
    }

    /// <summary>Whether a voice is one of the two that only the shop hands out.</summary>
    /// <param name="voice">Voice index to test.</param>
    public static bool IsNamedVoice(int voice) => voice is LastMaleVoice or LastVoice - VoiceBase;

    /// <summary>The first voice of a gender, which every character may use.</summary>
    /// <param name="gender">Gender index.</param>
    public static int GetFirstVoice(int gender) => FirstVoice - VoiceBase + gender * VoicesPerGender;

    /// <summary>Position of a slot in the client's skin table, or null when it is not a skin.</summary>
    /// <param name="gearSlot">Slot to look up.</param>
    public static int? FindSkinIndex(int gearSlot)
    {
        if (gearSlot is LoveBox or TankBox)
        {
            return BoxSkinIndex;
        }

        return WeaponSkinIndexes.TryGetValue(gearSlot, out var index) ? index : null;
    }

    /// <summary>
    /// Value the client's skin table holds for a skin. A weapon's is the colour; the
    /// boxes share one position, where one is the Tank Box and two the Love Box
    /// (<c>savemgo.dll</c>, <c>0x101a4100</c>).
    /// </summary>
    /// <param name="gear">Skin to describe.</param>
    public static int GetSkinValue(ShopGear gear) => gear.GearSlot switch
    {
        TankBox => 1,
        LoveBox => 2,
        _ => gear.Color,
    };

    /// <summary>Gender index an item is limited to, or null when anyone may wear it.</summary>
    /// <param name="gear">Gear to test.</param>
    public static int? FindRequiredGender(ShopGear gear)
    {
        var slot = gear.GearSlot;
        if (IsVoice(slot))
        {
            return gear.Color <= LastMaleVoice ? MaleGender : FemaleGender;
        }

        if (IsFace(slot))
        {
            return slot < FemaleFaceBase ? MaleGender : FemaleGender;
        }

        if (IsAccessory(slot))
        {
            // The masks come in pairs, the male one first.
            return (slot - FirstAccessory) % 2 == 0 ? MaleGender : FemaleGender;
        }

        return slot switch
        {
            MaleOutfit => MaleGender,
            FemaleOutfit => FemaleGender,
            FacePaint when gear.Color == FemaleFacePaint => FemaleGender,
            _ => null,
        };
    }
}
