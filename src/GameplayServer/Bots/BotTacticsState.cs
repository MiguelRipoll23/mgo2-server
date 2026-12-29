namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What a bot remembers between beats about the fight it is in and the walk it
/// is on: who it last saw and where, when its reaction lets it fire, how long it
/// has held its aim, the side-step it is taking and whether it is keeping its
/// head down.
/// </summary>
/// <remarks>
/// It is the body's and not the decision layer's, because every value here is
/// read and written on the beat the body moves and fires, and it is cleared on
/// a respawn with the rest of the body (<see cref="Reset"/>).
/// </remarks>
public sealed class BotTacticsState
{
    /// <summary>
    /// How far the next round's aim is off, in standard deviations
    /// (<see cref="BotAimJitterUtils"/>), or <c>null</c> before the first aim of a life.
    /// </summary>
    public (float Side, float Up)? AimError { get; set; }

    /// <summary>When the crouch a near miss put the bot in ends.</summary>
    public long CrouchUntilMilliseconds { get; set; }

    /// <summary>Whether the bot is crouched on this beat.</summary>
    public bool Crouched { get; set; }

    /// <summary>The enemy the bot's reaction and aim are timed against.</summary>
    public byte AcquiredSlot { get; set; } = BotBodyState.NoTarget;

    /// <summary>When the bot's reaction to <see cref="AcquiredSlot"/> lets it fire.</summary>
    public long ReactionUntilMilliseconds { get; set; }

    /// <summary>When the bot first held its aim on <see cref="AcquiredSlot"/>.</summary>
    public long OnTargetSinceMilliseconds { get; set; }

    /// <summary>The enemy the bot last saw, or <see cref="BotBodyState.NoTarget"/>.</summary>
    public byte LastSeenSlot { get; set; } = BotBodyState.NoTarget;

    /// <summary>Where it last saw that enemy, at body height.</summary>
    public BotPosition? LastSeenPosition { get; set; }

    /// <summary>When it last saw that enemy.</summary>
    public long LastSeenMilliseconds { get; set; }

    /// <summary>The enemy that last shot at the bot, which it turns to face.</summary>
    public byte ThreatSlot { get; set; } = BotBodyState.NoTarget;

    /// <summary>When the bot stops turning to that enemy.</summary>
    public long ThreatUntilMilliseconds { get; set; }

    /// <summary>The point of the patrol the bot is walking to.</summary>
    public BotPosition? PatrolTarget { get; set; }

    /// <summary>When the bot gives up on a patrol point it has not reached.</summary>
    public long PatrolGiveUpMilliseconds { get; set; }

    /// <summary>The side-step the bot is taking while it fights.</summary>
    public BotPosition? StrafeTarget { get; set; }

    /// <summary>When the bot may choose its next side-step.</summary>
    public long NextStrafeMilliseconds { get; set; }

    /// <summary>The target's position on the beat its speed was last measured.</summary>
    public (float X, float Z, long Milliseconds)? TargetTrack { get; set; }

    /// <summary>The target's measured speed over the ground, in stage units a second.</summary>
    public float TargetSpeed { get; set; }

    /// <summary>When the SOP link action the bot is in ends, or zero outside one.</summary>
    public long LinkUntilMilliseconds { get; set; }

    /// <summary>When the bot next looks for a team mate to link with; zero until it has spawned.</summary>
    public long NextLinkMilliseconds { get; set; }

    /// <summary>What the round's rule asks of the bot, or <c>null</c> to patrol.</summary>
    public BotOrder? Order { get; set; }

    /// <summary>What the rule looked like when <see cref="Order"/> was worked out.</summary>
    public int OrderStamp { get; set; }

    /// <summary>When the order is worked out again.</summary>
    public long NextOrderMilliseconds { get; set; }

    /// <summary>Until when an order no way leads to is left alone.</summary>
    public long OrderBlockedUntilMilliseconds { get; set; }

    /// <summary>The spot the bot holds around what it guards.</summary>
    public BotPosition? Post { get; set; }

    /// <summary>When it moves to another spot.</summary>
    public long PostUntilMilliseconds { get; set; }

    /// <summary>What its hands do for the rule.</summary>
    public Rules.RuleBotAction Action { get; set; }

    /// <summary>When it began <see cref="Action"/>.</summary>
    public long ActionStartedMilliseconds { get; set; }

    /// <summary>Whether the bot wears the stealth camouflage.</summary>
    public bool WearsStealth { get; set; }

    /// <summary>The SOP outage that has the bot staggering.</summary>
    public BotOutageState Outage { get; } = new();

    /// <summary>Forgets the fight and the walk, because the body has respawned.</summary>
    public void Reset()
    {
        Outage.Reset();
        Order = null;
        OrderStamp = 0;
        NextOrderMilliseconds = 0;
        OrderBlockedUntilMilliseconds = 0;
        Post = null;
        PostUntilMilliseconds = 0;
        Action = Rules.RuleBotAction.None;
        ActionStartedMilliseconds = 0;
        AimError = null;
        CrouchUntilMilliseconds = 0;
        Crouched = false;
        AcquiredSlot = BotBodyState.NoTarget;
        ReactionUntilMilliseconds = 0;
        OnTargetSinceMilliseconds = 0;
        LastSeenSlot = BotBodyState.NoTarget;
        LastSeenPosition = null;
        LastSeenMilliseconds = 0;
        ThreatSlot = BotBodyState.NoTarget;
        ThreatUntilMilliseconds = 0;
        PatrolTarget = null;
        PatrolGiveUpMilliseconds = 0;
        StrafeTarget = null;
        NextStrafeMilliseconds = 0;
        TargetTrack = null;
        TargetSpeed = 0f;
        LinkUntilMilliseconds = 0;
        NextLinkMilliseconds = 0;
    }
}
