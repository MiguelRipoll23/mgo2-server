namespace Mgo2Server.Shared.Types;

/// <summary>
/// The ELF's weapon master table: 141 rows, and a row's position is its id, which is
/// the byte the wire carries wherever a weapon is named.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read out of the image, not out of a capture.</b> The table sits at vaddr
/// <c>0x1035834</c> with a stride of <c>0x2c</c>, and its first column is each row's
/// display name (<c>docs/WEAPONS.md</c> carries the category bitmask, the non-lethal
/// flag and the live anchors as well). The ids are the confirmed layer: a round's tally
/// list is indexed by them, <see cref="Knife"/> is where a knife kill lands and
/// <see cref="MosinNagant"/> where a Mosin faint does, and the replay console's item table
/// names <c>0x14</c> the P90, the one row a capture has also been read on
/// (<see cref="WorldObjectItem.P90"/>). The names are the table's own strings and sit
/// one tier lower: it lists a duplicate SBS (36 and 74) and repeats PUNCH, CLAYMORE,
/// DOLL, GROUND FIRE and seven SURPRESSOR rows. Where a string repeats, the later
/// member carries its id and the table's string in a comment, so every member stays
/// distinct and traceable to its row.
/// </para>
/// <para>
/// <b>A weapon mgo2pc.com names takes mgo2pc.com's name.</b> The site's weapon list (its
/// room settings' Weapons tab) is the source of truth for every weapon it covers, written
/// as a C# identifier: <see cref="Mk2"/> rather than the table's RUGER, <see cref="Vz83"/>
/// rather than SKORPION, <see cref="SVD"/> rather than DRAGNOV,
/// <see cref="SleepingGasMine"/> rather than SLEEP CLAYMORE. The rest keep the table's string.
/// </para>
/// <para>
/// <b>The one member that is not a row.</b> <see cref="Unreported"/> is <c>0xff</c>, the
/// value a weapon-select family carries for a player who reported nothing. No table row
/// has that id, and the reference host publishes it in every row nobody filled.
/// </para>
/// </remarks>
public enum WeaponIdentifier : byte
{
    /// <summary>A weapon-select family nobody has reported; not a table row.</summary>
    Unreported = 0xFF,

    None = 0,
    Knife = 1,
    Mk2 = 2,
    Operator = 3,
    Mk23 = 4,
    Pmm = 5,
    Fiveseven = 6,
    GSR = 7,
    DesertEagle = 8,
    DEagleL = 9,
    Thor = 10,
    M1911A1 = 11,
    RaceGun = 12,
    GunDelSol = 13,
    Pss = 14,
    G18C = 15,
    T17 = 16,
    MP7 = 17,
    MP5SD2 = 18,
    Ingram = 19,
    P90 = 20,
    Bizon = 21,
    Patriot = 22,
    Vz83 = 23,
    M4Custom = 24,
    AK102 = 25,
    G3A3 = 26,
    AN94 = 27,
    Fal = 28,
    Tane = 29,
    Mk17 = 30,
    XM8 = 31,
    Lmg = 32,
    HK21E = 33,
    Pk = 34,
    M60E4 = 35,
    Sbs = 36,
    M870Custom = 37,
    Saiga12 = 38,
    VSS = 39,
    M82A2 = 40,
    DSR1 = 41,
    M14EBR = 42,
    MosinNagant = 43,
    SVD = 44,
    Railgun = 45,
    Mgl140 = 46,
    XM25 = 47,
    Stinger = 48,
    Javelin = 49,
    RPG7 = 50,
    M72A3 = 51,
    Grenade = 52,
    WPGrenade = 53,
    StunGrenade = 54,
    ChaffGrenade = 55,
    SmokeGrenade = 56,
    SmokeGrenadeRed = 57,
    SmokeGrenadeGreen = 58,
    SmokeGrenadeYellow = 59,
    SmokeGP = 60,
    PetroBomb = 61,
    EmptyMagazine = 62,
    EmpGrenade = 63,
    Claymore = 64,
    SleepingGasMine = 65,
    C4 = 66,
    SleepingGasSatchel = 67,
    BaseBuster = 68,
    Book = 69,
    AffectBook = 70,
    Doll = 71,
    Doll72 = 72,  // table "DOLL"
    Shield = 73,
    Masterkey = 74,  // table "SBS"
    XM320 = 75,
    GP30 = 76,
    Suppressor = 77,
    Suppressor78 = 78,  // table "SURPRESSOR"
    Suppressor79 = 79,  // table "SURPRESSOR"
    Suppressor80 = 80,  // table "SURPRESSOR"
    Suppressor81 = 81,  // table "SURPRESSOR"
    Suppressor82 = 82,  // table "SURPRESSOR"
    Suppressor83 = 83,  // table "SURPRESSOR"
    Scope = 84,
    DotSight = 85,
    MP7Dotsight = 86,
    Light = 87,
    LaserSight = 88,
    Light89 = 89,  // table "LIGHT"
    GripA = 90,
    GripB = 91,
    RexVulcan = 92,
    RexMissile = 93,
    RexLaser = 94,
    Nighthawk = 95,
    AkKnife = 96,
    ThrowKnife = 97,
    ThrowMachete = 98,
    WpParacord = 99,
    XM8Short = 100,
    XM8Long = 101,
    XM8Jona = 102,
    Mortarbomb = 103,
    M2 = 104,
    Core = 105,
    Claymore106 = 106,  // table "CLAYMORE"
    Kick = 107,
    Punch = 108,
    Punch109 = 109,  // table "PUNCH"
    Stomp = 110,
    Rolling = 111,
    Cqc = 112,
    RollingDrum = 113,
    MK2Spark = 114,
    DoorAttack = 115,
    DrumCan = 116,
    GroundFire = 117,
    GroundFire118 = 118,  // table "GROUND FIRE"
    AnimalStrong = 119,
    C4Trigger = 120,
    SleepC4Trigger = 121,
    Injection = 122,
    CriticalKnife = 123,
    ExplosionSmall = 124,
    ExplosionMiddle = 125,
    ExplosionLarge = 126,
    Tornado = 127,
    Gekkovulcan = 128,
    Gekkomissile = 129,
    GkKick = 130,
    GkStomp = 131,
    RexKick = 132,
    RexBody = 133,
    RayVulcan = 134,
    RayMissile = 135,
    RayCutter = 136,
    RayKick = 137,
    RayBody = 138,
    Binocular = 139,
    ENVG = 140,
}
