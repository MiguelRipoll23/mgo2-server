namespace Mgo2Server.Shared.Domain.Games;

/// <summary>
/// The detail counters of a round report, in wire order: the <c>int16[66]</c> at
/// <c>0x2F</c> of <c>0x4390</c>, which <c>StatReport_SendRoundReportForSlot</c>
/// (MGO2.ELF 0x27C7A8) writes.
/// </summary>
public enum RoundDetailCounter
{
    /// <summary>Longest run of kills of the stage.</summary>
    ConsecutiveKills = 0,
    /// <summary>Longest run of deaths of the stage.</summary>
    ConsecutiveDeaths = 1,
    /// <summary>Longest run of headshot kills of the stage.</summary>
    ConsecutiveHeadshots = 2,
    /// <summary>Suicides.</summary>
    Suicides = 3,
    /// <summary>Times the player was stunned, by itself included.</summary>
    TimesStunned = 4,
    /// <summary>Team mates killed.</summary>
    FriendlyKills = 5,
    /// <summary>Team mates stunned.</summary>
    FriendlyStuns = 6,
    /// <summary>Salutes.</summary>
    Salutes = 7,
    /// <summary>Preset radio messages sent.</summary>
    PresetRadioMessages = 8,
    /// <summary>Text messages sent.</summary>
    TextMessages = 9,
    /// <summary>CQC attacks given.</summary>
    CqcGiven = 10,
    /// <summary>CQC attacks taken.</summary>
    CqcTaken = 11,
    /// <summary>Rolls.</summary>
    Rolls = 12,
    /// <summary>Seconds the ENVG was worn.</summary>
    NightVisionSeconds = 13,
    /// <summary>Seconds as a dedicated host.</summary>
    DedicatedHostSeconds = 14,
    /// <summary>Catapult uses.</summary>
    CatapultUses = 15,
    /// <summary>Boosts given to team mates.</summary>
    BoostsGiven = 16,
    /// <summary>Deaths by falling.</summary>
    FallingDeaths = 17,
    /// <summary>Times caught in a trap.</summary>
    TimesTrapped = 18,
    /// <summary>Scans performed.</summary>
    Scans = 19,
    /// <summary>Seconds in a cardboard box.</summary>
    BoxSeconds = 20,
    /// <summary>Cardboard box uses.</summary>
    BoxUses = 21,
    /// <summary>Melee hits dealt.</summary>
    MeleeHits = 22,
    /// <summary>Melee hits taken.</summary>
    MeleeHitsTaken = 23,
    /// <summary>Longest run of Team Deathmatch rounds survived.</summary>
    TeamDeathmatchSurvivals = 24,
    /// <summary>Bases conquered.</summary>
    BasesConquered = 25,
    /// <summary>SOP destabilizer uses.</summary>
    DestabilizerUses = 26,
    /// <summary>GA-KO saved.</summary>
    RescueTargetsSaved = 27,
    /// <summary>GA-KO defended.</summary>
    RescueTargetsDefended = 28,
    /// <summary>GA-KO pickups.</summary>
    RescueTargetPickups = 29,
    /// <summary>Rescue rounds fully defended.</summary>
    RescueRoundsDefended = 30,
    /// <summary>Rescue teams wiped alone.</summary>
    RescueTeamWipes = 31,
    /// <summary>Team Sneaking: enemies spotted.</summary>
    EnemiesSpotted = 32,
    /// <summary>Team Sneaking: times spotted.</summary>
    TimesSpotted = 33,
    /// <summary>Capture goals.</summary>
    CaptureGoals = 34,
    /// <summary>Team mates woken.</summary>
    TeamMatesWoken = 35,
    /// <summary>Kill combo points.</summary>
    ComboPoints = 36,
    /// <summary>Assists.</summary>
    Assists = 37,
    /// <summary>Deaths by the headshots-only penalty.</summary>
    HeadshotOnlyPenaltyDeaths = 38,
    /// <summary>Kills of the player in first place.</summary>
    LeaderKills = 39,
    /// <summary>Time spent capturing bases.</summary>
    BaseCaptureTime = 40,
    /// <summary>First GA-KO pickups of a round.</summary>
    RescueFirstPickups = 41,
    /// <summary>Time carrying GA-KO.</summary>
    RescueCarryTime = 42,
    /// <summary>Team Sneaking: first pickups.</summary>
    TeamSneakingFirstPickups = 43,
    /// <summary>Team Sneaking: carry time.</summary>
    TeamSneakingCarryTime = 44,
    /// <summary>Team Sneaking: goals.</summary>
    TeamSneakingGoals = 45,
    /// <summary>Targets put in a Capture goal.</summary>
    CapturePuts = 46,
    /// <summary>Body searches as Snake.</summary>
    SnakeBodySearches = 47,
    /// <summary>Dog tags collected as Snake.</summary>
    SnakeDogTags = 48,
    /// <summary>Wins as Snake.</summary>
    SnakeWins = 49,
    /// <summary>Sneaking: hold-ups.</summary>
    SneakingHoldUps = 50,
    /// <summary>Kills of Snake.</summary>
    SnakeKills = 51,
    /// <summary>Mk.II destroyed.</summary>
    MarkTwoKills = 52,
    /// <summary>Times the player spotted Snake.</summary>
    SnakeSpotted = 53,
    /// <summary>Times spotted as Snake.</summary>
    TimesSpottedAsSnake = 54,
    /// <summary>Times first to spot Snake in a life.</summary>
    SnakeFirstSpots = 55,
    /// <summary>Rounds played as Snake.</summary>
    RoundsAsSnake = 56,
    /// <summary>Knock-outs dealt as Mk.II.</summary>
    MarkTwoKnockouts = 57,
    /// <summary>Stealth Deathmatch: successful survivals.</summary>
    StealthDeathmatchSurvivals = 58,
    /// <summary>Bomb: bases destroyed.</summary>
    BombBasesDestroyed = 59,
    /// <summary>Bomb: successful disarms.</summary>
    BombDisarms = 60,
    /// <summary>Solo Capture: a counter no screen shows.</summary>
    SoloCaptureCounter = 61,
    /// <summary>Race: checkpoints passed.</summary>
    RaceCheckpoints = 62,
    /// <summary>A counter of every rule the client gives no name.</summary>
    FirstUnnamed = 63,
    /// <summary>A counter of every rule the client gives no name.</summary>
    SecondUnnamed = 64,
    /// <summary>A counter of every rule the client gives no name.</summary>
    ThirdUnnamed = 65,
}
