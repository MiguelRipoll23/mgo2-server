namespace Mgo2Server.GameLobbyServer.Commands.Game.Characters;

/// <summary>
/// The downloadable content and later updates a character has, one bit each: the content
/// mask of 0x4101, tested by <c>is_content_mask_bit_set</c> (<c>0xF04238</c>).
/// </summary>
/// <remarks>
/// The client tests bits 0 to 55. No test was found of bits 3, 6, 9, 22 to 26 and 43. The
/// track titles are the game's own, from the track table at <c>0xFEDB64</c>. The expansion
/// packs themselves (GENE, MEME and SCENE) are not here: they are in the character list of
/// the account lobby, 0x3049.
/// </remarks>
[Flags]
public enum UnlockedContent : ulong
{
    /// <summary>No content.</summary>
    None = 0,

    /// <summary>The Team Sneaking rule and the headshots-only option.</summary>
    TeamSneaking = 1UL << 0,

    /// <summary>
    /// The Grade Point Ranking of the clans (<c>0xA9E98C</c>). Without it the ranking page says
    /// that nothing has been tabulated yet.
    /// </summary>
    GradePointRanking = 1UL << 1,

    /// <summary>
    /// Reward points (<c>0xA9E9C4</c>): the REWARDS counter of the lobby, the Reward Shop, the
    /// Reward Ranking, the longer clan card and the face paint of the appearance screen.
    /// </summary>
    RewardPoints = 1UL << 2,

    /// <summary>The "Lock On (AUTO AIM)" option of a room. Without it lock on is always enabled.</summary>
    LockOnOption = 1UL << 4,

    /// <summary>"Quick-Join a Game" in the lobby and the "Allow Quick-Join" option of a room.</summary>
    QuickJoin = 1UL << 5,

    /// <summary>The Stealth Deathmatch rule.</summary>
    StealthDeathmatch = 1UL << 7,

    /// <summary>The Interval rule.</summary>
    Interval = 1UL << 8,

    /// <summary>The Bomb rule.</summary>
    Bomb = 1UL << 10,

    /// <summary>The Sneaking Capture rule.</summary>
    SneakingCapture = 1UL << 11,

    /// <summary>The Race rule.</summary>
    Race = 1UL << 12,

    /// <summary>
    /// The Patriot: its entry in the weapon restrictions of a room, and the weapon and the badge of
    /// a player chosen as a Patriot (<c>0x4185</c>, bit 1 of <see cref="FeatureFlags.MainMenuFlags"/>).
    /// </summary>
    Patriot = 1UL << 13,

    /// <summary>"Tournament Chart" in the action menu of the tournament list.</summary>
    TournamentListChart = 1UL << 14,

    /// <summary>The Icebound Inferno map, number 11. Without it the map lists skip it or show "????".</summary>
    IceboundInferno = 1UL << 15,

    /// <summary>The prize matches of Survival.</summary>
    SurvivalPrizeMatches = 1UL << 16,

    /// <summary>Old Snake as a unique character.</summary>
    OldSnake = 1UL << 17,

    /// <summary>
    /// "MGO EYES", a column by the development staff, in the lobby menu (<c>0x990EFC</c>). The
    /// reference server leaves it off.
    /// </summary>
    MgoEyes = 1UL << 18,

    /// <summary>"Tournament Chart" in the team menu of the events.</summary>
    EventTeamChart = 1UL << 19,

    /// <summary>
    /// Leaves the Patriot in the weapons of every player (<c>0xB197BC</c>) instead of only those
    /// chosen as a Patriot, whose badge it hides. The reference server leaves it off.
    /// </summary>
    PatriotForEveryone = 1UL << 20,

    /// <summary>
    /// Takes the Reward Shop out of the lobby menu (<c>0xA01F50</c>). The only bit that removes
    /// something, so the reference server leaves it off.
    /// </summary>
    RewardShopClosed = 1UL << 21,

    /// <summary>Bits 22, 23, 26 and 43, which the reference server sets and no code was found to test.</summary>
    Unread = (1UL << 22) | (1UL << 23) | (1UL << 26) | (1UL << 43),

    /// <summary>Metal Gear (Escape).</summary>
    MusicMetalGearEscape = 1UL << 27,

    /// <summary>Metal Gear 2: Solid Snake (Zanzibar Breeze).</summary>
    MusicMetalGear2ZanzibarBreeze = 1UL << 28,

    /// <summary>Metal Gear Solid (Blast Furnace).</summary>
    MusicMetalGearSolidBlastFurnace = 1UL << 29,

    /// <summary>Metal Gear Solid 2 (Countdown to Disaster).</summary>
    MusicMetalGearSolid2CountdownToDisaster = 1UL << 30,

    /// <summary>Metal Gear Solid 3 (Shagohod).</summary>
    MusicMetalGearSolid3Shagohod = 1UL << 31,

    /// <summary>Metal Gear AC!D (Niko2).</summary>
    MusicMetalGearAcidNiko2 = 1UL << 32,

    /// <summary>Metal Gear AC!D 2 (Duality).</summary>
    MusicMetalGearAcid2Duality = 1UL << 33,

    /// <summary>Metal Gear Solid: Portable Ops (Show Time).</summary>
    MusicPortableOpsShowTime = 1UL << 34,

    /// <summary>Metal Gear Solid: Peace Walker (Theme).</summary>
    MusicPeaceWalkerTheme = 1UL << 35,

    /// <summary>Zone Of The Enders (Global 1).</summary>
    MusicZoneOfTheEndersGlobal1 = 1UL << 36,

    /// <summary>Z.O.E. The 2nd Runner (Zakat).</summary>
    MusicSecondRunnerZakat = 1UL << 37,

    /// <summary>Metal Gear Solid: Peace Walker (Heavens Divide).</summary>
    MusicPeaceWalkerHeavensDivide = 1UL << 38,

    /// <summary>MGS: PW (Koi no Yokushiryoku).</summary>
    MusicPeaceWalkerKoiNoYokushiryoku = 1UL << 39,

    /// <summary>Metal Gear Solid: Peace Walker (Heavy Arms).</summary>
    MusicPeaceWalkerHeavyArms = 1UL << 40,

    /// <summary>Metal Gear Solid: Peace Walker (Tank).</summary>
    MusicPeaceWalkerTank = 1UL << 41,

    /// <summary>Metal Gear Solid: Peace Walker (Helicopter).</summary>
    MusicPeaceWalkerHelicopter = 1UL << 42,

    /// <summary>Metal Gear Solid: Peace Walker (Pupa).</summary>
    MusicPeaceWalkerPupa = 1UL << 44,

    /// <summary>Metal Gear Solid: Peace Walker (Chrysalis).</summary>
    MusicPeaceWalkerChrysalis = 1UL << 45,

    /// <summary>Metal Gear Solid: Peace Walker (Cocoon).</summary>
    MusicPeaceWalkerCocoon = 1UL << 46,

    /// <summary>Metal Gear Solid: Peace Walker (Peace Walker).</summary>
    MusicPeaceWalkerPeaceWalker = 1UL << 47,

    /// <summary>Metal Gear Solid: Peace Walker (Gear Rex).</summary>
    MusicPeaceWalkerGearRex = 1UL << 48,

    /// <summary>Metal Gear Solid: Peace Walker (Zero Allies!).</summary>
    MusicPeaceWalkerZeroAllies = 1UL << 49,

    /// <summary>Metal Gear Solid: Peace Walker (Battle). The reference server leaves it locked.</summary>
    MusicPeaceWalkerBattle = 1UL << 50,

    /// <summary>Metal Gear Solid: Peace Walker (Outdoor Theme).</summary>
    MusicPeaceWalkerOutdoorTheme = 1UL << 51,

    /// <summary>Metal Gear Solid: Peace Walker (Indoor Theme).</summary>
    MusicPeaceWalkerIndoorTheme = 1UL << 52,

    /// <summary>Metal Gear Arcade.</summary>
    MusicMetalGearArcade = 1UL << 53,

    /// <summary>Metal Gear Arcade (Battle).</summary>
    MusicMetalGearArcadeBattle = 1UL << 54,

    /// <summary>Metal Gear Solid: Rising (E3 Theme). The reference server leaves it locked.</summary>
    MusicRisingE3Theme = 1UL << 55,
}
