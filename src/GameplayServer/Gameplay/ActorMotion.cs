namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// The motion an actor plays: the ten-bit number its position record carries in
/// bits 5 to 14 of the state word (<see cref="ActorPoseUtils"/>).
/// </summary>
/// <remarks>
/// <para>
/// <b>The number is the client's own.</b> <c>MGO2.ELF</c> writes the actor's current
/// motion there (<c>Player_SendPositionRecord</c>) and hands each range to one plug-in:
/// <c>normal</c> from <c>0x01</c>, <c>attack</c> <c>0x46</c>, <c>awake</c> <c>0x50</c>,
/// <c>behind</c> <c>0x53</c>, <c>jump</c> <c>0x8E</c>, <c>ladder</c> <c>0x9A</c>,
/// <c>elude</c> <c>0xAA</c>, <c>damage</c> <c>0xBC</c>, <c>cqc</c> <c>0xF9</c>,
/// <c>cbox</c> <c>0x144</c>, <c>carry</c> <c>0x154</c>, <c>book</c> <c>0x182</c>,
/// <c>captured</c> <c>0x199</c>, <c>carried</c> <c>0x1CD</c> and <c>gunpat</c> <c>0x1DF</c>.
/// </para>
/// <para>
/// The names are ours, read off <c>.pcapngs/actions</c>: how long a motion lasts, what
/// it moves, what comes before and after it, and what the partner of a hold plays. A
/// motion no capture plays has no member; decoding keeps its number.
/// </para>
/// </remarks>
public enum ActorMotion : ushort
{
    /// <summary>No motion.</summary>
    None = 0x000,

    // Moving about.
    /// <summary>Standing still, aiming and firing included: <c>21 00</c>.</summary>
    Stand = 0x001,
    /// <summary>Crouched and still: <c>41 00</c>.</summary>
    Crouch = 0x002,
    /// <summary>Flat on the stomach: <c>61 00</c>.</summary>
    Prone = 0x003,
    /// <summary>Flat on the stomach, a second held form entered from <see cref="Prone"/>.</summary>
    ProneHold = 0x004,
    /// <summary>Going from a crouch down to the stomach: <c>A1 00</c>.</summary>
    CrouchToProne = 0x005,
    /// <summary>Getting up from the stomach to a crouch: <c>C1 00</c>.</summary>
    ProneToCrouch = 0x006,
    /// <summary>Getting up from the stomach to the feet: <c>E1 00</c>.</summary>
    ProneToStand = 0x007,
    /// <summary>Rising from a crawl into a crouched walk: <c>01 01</c>.</summary>
    CrawlToCrouchWalk = 0x008,
    /// <summary>Rising from a crawl into a run: <c>21 01</c>.</summary>
    CrawlToRun = 0x009,
    /// <summary>Walking, or running with the run bit: <c>41 01</c>, <c>41 81</c>.</summary>
    Run = 0x00a,
    /// <summary>Walking crouched: <c>61 81</c>.</summary>
    CrouchWalk = 0x00b,
    /// <summary>Crawling: <c>81 01</c>.</summary>
    Crawl = 0x00c,
    /// <summary>Moving with the weapon ready: <c>C1 81</c>.</summary>
    AimWalk = 0x00e,
    /// <summary>Moving crouched with the weapon ready: <c>E1 81</c>.</summary>
    AimCrouchWalk = 0x00f,
    /// <summary>Rolling from the stomach onto the back.</summary>
    ProneRollOntoBack = 0x010,
    /// <summary>Stopping from a run on one foot.</summary>
    RunStopFirstFoot = 0x011,
    /// <summary>Stopping from a run on the other foot.</summary>
    RunStopSecondFoot = 0x012,
    /// <summary>The forward roll: <c>61 02</c>.</summary>
    ForwardRoll = 0x013,
    /// <summary>The forward roll's end on the feet: <c>81 02</c>.</summary>
    ForwardRollEnd = 0x014,
    /// <summary>The forward roll's end on the stomach.</summary>
    ForwardRollEndProne = 0x015,
    /// <summary>A dive, side flip or back-step, by the direction byte: <c>01 03</c>.</summary>
    Evade = 0x018,
    /// <summary>The end of an evasion.</summary>
    EvadeEnd = 0x019,
    /// <summary>Lying on the back.</summary>
    LieOnBack = 0x01b,
    /// <summary>The first beat after a throw's landing: <c>81 03</c>.</summary>
    ThrowLanding = 0x01c,
    /// <summary>Rolling from the stomach onto the back.</summary>
    RollOntoBack = 0x01d,
    /// <summary>Starting to move on the back.</summary>
    BackCrawlStart = 0x01e,
    /// <summary>Turning over from the back to the stomach: <c>01 04</c>.</summary>
    BackToProne = 0x020,
    /// <summary>Moving on the back.</summary>
    BackCrawl = 0x022,
    /// <summary>Getting up from the back to the feet.</summary>
    BackToStand = 0x023,
    /// <summary>The step up before a climb.</summary>
    StepUp = 0x02c,
    /// <summary>Firing a scoped or heavy weapon standing.</summary>
    HeavyFire = 0x02e,
    /// <summary>Firing a scoped or heavy weapon crouched.</summary>
    HeavyFireCrouched = 0x02f,
    /// <summary>On the stomach after a blast; the client plays it as <see cref="Prone"/>.</summary>
    BlastProne = 0x030,
    /// <summary>On the back after a blast; the client plays it as <see cref="LieOnBack"/>.</summary>
    BlastOnBack = 0x031,
    /// <summary>Starting a SOP link.</summary>
    SopLinkStart = 0x03f,
    /// <summary>Holding a SOP link, which is what links: <c>01 08</c>.</summary>
    SopLinkHold = 0x040,
    /// <summary>Ending a SOP link.</summary>
    SopLinkEnd = 0x041,

    // Setting things down and waking a team mate.
    /// <summary>Setting a mine, a magazine or C4 down.</summary>
    PlaceItemStart = 0x046,
    /// <summary>The beat between setting an item down and rising.</summary>
    PlaceItem = 0x047,
    /// <summary>Rising after setting an item down.</summary>
    PlaceItemEnd = 0x048,
    /// <summary>Detonating C4.</summary>
    Detonate = 0x04f,
    /// <summary>Bending down to a team mate to wake them.</summary>
    WakeTeamMateStart = 0x050,
    /// <summary>The wake-up call to a team mate, or searching a knocked-out enemy.</summary>
    WakeUpCall = 0x051,
    /// <summary>Rising after waking a team mate.</summary>
    WakeTeamMateEnd = 0x052,

    // Wall cover.
    /// <summary>Backing onto a wall standing.</summary>
    CoverEnter = 0x054,
    /// <summary>Backing onto a wall crouched.</summary>
    CoverEnterCrouched = 0x055,
    /// <summary>Against a wall standing.</summary>
    Cover = 0x058,
    /// <summary>Against a wall crouched.</summary>
    CoverCrouched = 0x059,
    /// <summary>Against a wall crouched, a second held form.</summary>
    CoverCrouchedHold = 0x05a,
    /// <summary>Moving along a wall.</summary>
    CoverMove = 0x05c,
    /// <summary>Leaving a wall crouched.</summary>
    CoverLeaveCrouched = 0x05d,
    /// <summary>Leaning out from a wall, on the side the trailing byte names.</summary>
    CoverLean = 0x062,

    // Climbing, falling, ladders and hanging.
    /// <summary>Climbing up onto something.</summary>
    ClimbUp = 0x08e,
    /// <summary>Falling.</summary>
    Fall = 0x090,
    /// <summary>Landing.</summary>
    Land = 0x091,
    /// <summary>Landing from a height that hurts.</summary>
    LandHard = 0x092,
    /// <summary>Dropping off an edge.</summary>
    DropOff = 0x097,
    /// <summary>Vaulting over something.</summary>
    Vault = 0x099,
    /// <summary>Getting onto a ladder.</summary>
    LadderEnter = 0x09a,
    /// <summary>Getting off a ladder at the top.</summary>
    LadderLeaveTop = 0x09b,
    /// <summary>Holding still on a ladder.</summary>
    LadderHold = 0x0a4,
    /// <summary>Climbing a ladder.</summary>
    LadderClimb = 0x0a5,
    /// <summary>Letting go of an edge.</summary>
    HangRelease = 0x0ab,
    /// <summary>Lowering into a hang from an edge.</summary>
    HangEnter = 0x0ad,
    /// <summary>Hanging from an edge.</summary>
    Hang = 0x0af,
    /// <summary>Pulling up from a hang.</summary>
    HangPullUp = 0x0b0,
    /// <summary>Moving along an edge one way.</summary>
    HangMoveFirstSide = 0x0b3,
    /// <summary>Moving along an edge the other way.</summary>
    HangMoveSecondSide = 0x0b4,
    /// <summary>Dropping from a hang.</summary>
    HangDrop = 0x0b9,

    // Taking damage.
    /// <summary>Flinching from a hit standing.</summary>
    Flinch = 0x0bc,
    /// <summary>Flinching from a hit crouched.</summary>
    FlinchCrouched = 0x0be,
    /// <summary>Flinching from a hit on the stomach.</summary>
    FlinchProne = 0x0c0,
    /// <summary>Flinching from a hit on the back.</summary>
    FlinchOnBack = 0x0c1,
    /// <summary>Knocked over by a blow.</summary>
    KnockedOver = 0x0c2,
    /// <summary>Thrown by a blast: <c>A1 18</c>.</summary>
    BlastThrown = 0x0c5,
    /// <summary>Knocked over by a blow, another way; the motion after it is a third.</summary>
    KnockedOverSecond = 0x0c8,
    /// <summary>On the floor after a blow, still conscious.</summary>
    KnockedOverDown = 0x0ca,
    /// <summary>Dead: <c>22 1A</c>.</summary>
    Dead = 0x0d1,
    /// <summary>Falling stunned from a stab or a weapon butt.</summary>
    StunFall = 0x0d3,
    /// <summary>Falling stunned out of a hold: <c>81 1A</c>.</summary>
    StunFallFromHold = 0x0d4,
    /// <summary>Stunned by a throw to the ground: <c>C1 1A</c>.</summary>
    StunThrown = 0x0d6,
    /// <summary>Stunned on the stomach: <c>E1 1A</c>.</summary>
    StunnedProne = 0x0d7,
    /// <summary>Stunned on the back: <c>01 1B</c>.</summary>
    StunnedOnBack = 0x0d8,
    /// <summary>Coming round from <see cref="StunnedProne"/>.</summary>
    StunRecoverProne = 0x0da,
    /// <summary>Coming round from <see cref="StunnedOnBack"/>.</summary>
    StunRecoverOnBack = 0x0db,
    /// <summary>Falling asleep standing.</summary>
    FallAsleep = 0x0dc,
    /// <summary>Falling asleep crouched.</summary>
    FallAsleepCrouched = 0x0dd,
    /// <summary>Asleep: <c>01 1C</c>.</summary>
    Asleep = 0x0e0,
    /// <summary>Waking up.</summary>
    WakeUp = 0x0e4,
    /// <summary>Reacting to coloured smoke.</summary>
    SmokeReaction = 0x0e6,
    /// <summary>Hit by a stunning stab standing.</summary>
    StunHit = 0x0ef,
    /// <summary>Hit by a stunning stab crouched.</summary>
    StunHitCrouched = 0x0f0,

    // CQC, on the attacker.
    /// <summary>Reaching for a target: <c>21 1F</c>.</summary>
    CqcReach = 0x0f9,
    /// <summary>A punch or kick: <c>41 1F</c>.</summary>
    CqcStrike = 0x0fa,
    /// <summary>Throwing the target to the ground: <c>81 1F</c>.</summary>
    CqcThrow = 0x0fc,
    /// <summary>Catching the target: <c>A1 1F</c>.</summary>
    CqcCatch = 0x0fd,
    /// <summary>Pulling the target into a hold: <c>C1 1F</c>.</summary>
    CqcPull = 0x0fe,
    /// <summary>Pulling the target into a hold from another side: <c>E1 1F</c>.</summary>
    CqcPullSecond = 0x0ff,
    /// <summary>Catching the target from another side: <c>01 20</c>.</summary>
    CqcCatchSecond = 0x100,
    /// <summary>The second half of <see cref="CqcPull"/>: <c>21 20</c>.</summary>
    CqcPullEnd = 0x101,
    /// <summary>The second half of <see cref="CqcPullSecond"/>: <c>41 20</c>.</summary>
    CqcPullSecondEnd = 0x102,
    /// <summary>Holding the target: <c>61 20</c>.</summary>
    CqcHold = 0x103,
    /// <summary>Letting a choked-out body fall.</summary>
    CqcRelease = 0x105,
    /// <summary>Finishing the target in the hold: <c>41 21</c>.</summary>
    CqcFinish = 0x10a,
    /// <summary>Choking the target: <c>A1 21</c>.</summary>
    CqcChoke = 0x10d,
    /// <summary>The pause between chokes: <c>C1 21</c>.</summary>
    CqcChokePause = 0x10e,
    /// <summary>Scanning the held target, which hacks its SOP. Read from the client.</summary>
    CqcScan = 0x110,
    /// <summary>A reach that caught nobody.</summary>
    CqcMiss = 0x112,
    /// <summary>Reaching for a target crouched: <c>61 23</c>.</summary>
    CqcCrouchedReach = 0x11b,
    /// <summary>Throwing the target to the ground crouched: <c>81 23</c>.</summary>
    CqcCrouchedThrow = 0x11c,
    /// <summary>Catching a target that faces the attacker, crouched: <c>A1 23</c>.</summary>
    CqcCrouchedCatchFront = 0x11d,
    /// <summary>Catching a target that faces away, crouched: <c>C1 23</c>.</summary>
    CqcCrouchedCatchBehind = 0x11e,
    /// <summary>Holding the target crouched: <c>E1 23</c>.</summary>
    CqcCrouchedHold = 0x11f,
    /// <summary>Letting go of the target crouched: <c>01 24</c>.</summary>
    CqcCrouchedRelease = 0x120,
    /// <summary>Finishing the target in the crouched hold: <c>61 24</c>.</summary>
    CqcCrouchedFinish = 0x123,
    /// <summary>Choking the target crouched: <c>E1 24</c>.</summary>
    CqcCrouchedChoke = 0x127,
    /// <summary>The pause between crouched chokes: <c>01 25</c>.</summary>
    CqcCrouchedChokePause = 0x128,
    /// <summary>Scanning the held target crouched, which hacks its SOP. Read from the client.</summary>
    CqcCrouchedScan = 0x12a,
    /// <summary>A blow with the weapon's butt.</summary>
    ButtStrike = 0x133,
    /// <summary>A blow with the weapon's butt that catches the target.</summary>
    ButtStrikeCatch = 0x135,
    /// <summary>Snake shaking down an enemy who has surrendered, its last part first. Read from the client.</summary>
    ShakeDownReverse = 0x13d,
    /// <summary>Snake shaking down an enemy who has surrendered. Read from the client.</summary>
    ShakeDown = 0x141,

    // The cardboard box, and carrying a body.
    /// <summary>Still inside the cardboard box: <c>81 28</c>.</summary>
    BoxStill = 0x144,
    /// <summary>Moving inside the cardboard box: <c>A1 28</c>.</summary>
    BoxMove = 0x145,
    /// <summary>Coming to a stop inside the cardboard box.</summary>
    BoxStop = 0x146,
    /// <summary>Leaving the cardboard box.</summary>
    BoxLeave = 0x14d,
    /// <summary>Leaving the cardboard box while moving.</summary>
    BoxLeaveMoving = 0x14e,
    /// <summary>Lifting a body.</summary>
    CarryLift = 0x157,
    /// <summary>Standing with a body.</summary>
    CarryHold = 0x158,
    /// <summary>Moving with a body.</summary>
    CarryMove = 0x159,
    /// <summary>Putting a body down.</summary>
    CarryPutDown = 0x15a,

    // Caught by a magazine.
    /// <summary>Drawn to a magazine: <c>41 30</c>.</summary>
    MagazineNotice = 0x182,
    /// <summary>Drawn to a magazine, a second form.</summary>
    MagazineNoticeSecond = 0x183,
    /// <summary>Reading a magazine: <c>A1 30</c>.</summary>
    MagazineRead = 0x185,
    /// <summary>Reading a magazine, a second form. Read from the client.</summary>
    MagazineReadSecond = 0x186,
    /// <summary>Getting up from a magazine: <c>E1 30</c>.</summary>
    MagazineLeave = 0x187,
    /// <summary>Reading a magazine, a third form. Read from the client.</summary>
    MagazineReadThird = 0x18b,

    // CQC, on the target.
    /// <summary>Thrown to the ground: <c>21 33</c>.</summary>
    Thrown = 0x199,
    /// <summary>Caught by <see cref="CqcPullSecond"/>.</summary>
    CaughtSecond = 0x19a,
    /// <summary>Pulled by <see cref="CqcPullSecond"/>.</summary>
    PulledSecond = 0x19b,
    /// <summary>Caught by <see cref="CqcCatchSecond"/>.</summary>
    CaughtThird = 0x19d,
    /// <summary>Pulled by <see cref="CqcPullSecondEnd"/>.</summary>
    PulledThird = 0x19e,
    /// <summary>Settling into a hold after <see cref="PulledThird"/>.</summary>
    PulledThirdEnd = 0x1a0,
    /// <summary>Choked: <c>01 35</c>.</summary>
    Choked = 0x1a8,
    /// <summary>Finished in the hold by <see cref="CqcFinish"/>.</summary>
    FinishedInHold = 0x1aa,
    /// <summary>Held: <c>E1 35</c>.</summary>
    Held = 0x1af,
    /// <summary>Caught crouched from the front: <c>01 36</c>.</summary>
    CrouchedCaughtFront = 0x1b0,
    /// <summary>Caught crouched from behind: <c>21 36</c>.</summary>
    CrouchedCaughtBehind = 0x1b1,
    /// <summary>Held crouched: <c>41 36</c>.</summary>
    CrouchedHeld = 0x1b2,
    /// <summary>Let go from a crouched hold: <c>81 36</c>.</summary>
    CrouchedReleased = 0x1b4,
    /// <summary>Choked crouched: <c>E1 36</c>.</summary>
    CrouchedChoked = 0x1b7,
    /// <summary>The pause between crouched chokes: <c>01 37</c>.</summary>
    CrouchedChokedPause = 0x1b8,
    /// <summary>Finished in the hold by <see cref="CqcCrouchedFinish"/>: <c>21 37</c>. Read from the client.</summary>
    CrouchedFinishedInHold = 0x1b9,
    /// <summary>Caught and pulled into a hold: <c>41 37</c>.</summary>
    Caught = 0x1ba,
    /// <summary>Stunned in the hold by <see cref="CqcElectricKnife"/>. Read from the client.</summary>
    ElectrocutedInHold = 0x1c0,
    /// <summary>Stunned in the hold by <see cref="CqcCrouchedElectricKnife"/>. Read from the client.</summary>
    CrouchedElectrocutedInHold = 0x1c1,
    /// <summary>Shaken by a CQC blow.</summary>
    CqcStruck = 0x1c4,
    /// <summary>Lifted by a carrier: <c>01 3A</c>.</summary>
    CarriedLift = 0x1d0,
    /// <summary>Held by a carrier.</summary>
    CarriedHold = 0x1d1,
    /// <summary>Moved by a carrier: <c>41 3A</c>.</summary>
    CarriedMove = 0x1d2,
    /// <summary>Put down by a carrier.</summary>
    CarriedPutDown = 0x1d3,

    // Staggering while SOP is down, read from the client: each one's end is the number after it.
    /// <summary>Staggering standing: <c>E1 3B</c>.</summary>
    OutageStagger = 0x1df,
    /// <summary>Staggering standing, the other form: <c>21 3C</c>.</summary>
    OutageStaggerSecond = 0x1e1,
    /// <summary>Staggering crouched: <c>61 3C</c>.</summary>
    OutageStaggerCrouched = 0x1e3,
    /// <summary>Staggering crouched, the other form: <c>A1 3C</c>.</summary>
    OutageStaggerCrouchedSecond = 0x1e5,
    /// <summary>Writhing on the stomach: <c>E1 3C</c>.</summary>
    OutageStaggerProne = 0x1e7,
    /// <summary>Writhing on the back: <c>21 3D</c>.</summary>
    OutageStaggerOnBack = 0x1e9,

    // Surrendering at gunpoint.
    /// <summary>Standing with the hands up. Read from the client.</summary>
    HandsUp = 0x1ec,
    /// <summary>Hands up, the other pose. Read from the client.</summary>
    HandsUpLow = 0x1f1,

    // Scanning a stunned enemy.
    /// <summary>Getting down to a stunned enemy to scan it. Read from the client.</summary>
    ScanStart = 0x20e,
    /// <summary>Scanning a stunned enemy, which hacks its SOP: <c>E1 41</c>.</summary>
    Scan = 0x20f,
    /// <summary>Liquid Ocelot's electric knife on the held target: <c>01 58</c>. Read from the client.</summary>
    CqcElectricKnife = 0x2c0,
    /// <summary>The same crouched: <c>21 58</c>. Read from the client.</summary>
    CqcCrouchedElectricKnife = 0x2c1,
    /// <summary>Raiden holding a SOP link: <c>C1 59</c>. Read from the client.</summary>
    RaidenSopLinkHold = 0x2ce,
}
