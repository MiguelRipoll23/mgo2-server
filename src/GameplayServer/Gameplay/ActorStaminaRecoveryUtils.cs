namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// What gives an actor its stamina back, and how fast, in the client's points a minute out
/// of a bar of 1000. A minute, because the slowest rate is a fraction of a point a second.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing refills a body that only stands, walks or fights.</b> The host's own tick
/// (<c>PlayerHealth_Tick</c>, ELF <c>0x829390</c>) knows three sources for a body that is
/// awake, and they add up: sitting still in the cardboard box, reading a magazine, and
/// Meryl on the same side near by. None of them helps a bar that is empty.
/// </para>
/// <para>
/// <b>A body that is knocked out shakes itself awake.</b> Each frame, at 30 a second, gives
/// it a tenth of five more than its level, times its Recover skill. The level is how often
/// its player pressed a button in the last 30 frames, and travels in the condition record
/// (<see cref="ActorConditionUtils"/>). Level 20 makes 18.75 of the wire's points a second,
/// which is the 18.0 to 18.9 <c>cqc.pcapng</c> measures seven times.
/// </para>
/// <para>
/// <b>The rule can change both</b> (<see cref="StaminaPace"/>). A slow waker gets a fiftieth
/// of one more than its level instead, so level 20 takes 79 seconds and not 13. In practice
/// every bar also gains 20 points a frame once nothing has hit it for a second.
/// </para>
/// </remarks>
public static class ActorStaminaRecoveryUtils
{
    /// <summary>Role of Meryl among the unique characters.</summary>
    public const byte MerylRole = 2;

    /// <summary>How near Meryl has to be, in stage units.</summary>
    public const float MerylReach = 10_000f;

    /// <summary>How long a practice bar waits after a blow before it fills, in milliseconds.</summary>
    public const int PracticeWaitMilliseconds = 1_000;

    /// <summary>What a practice bar gains once it fills.</summary>
    public const int PracticePerMinute = 20 * FramesPerMinute;

    private const int BoxPerMinute = 10 * 60;
    private const int MagazinePerMinute = 50 * 60;
    private const int MerylPerMinute = 10 * 60;
    private const int PosingMerylPerMinute = 50 * 60;
    private const int FramesPerMinute = 30 * 60;
    private const int BaseLevel = 5;
    private const int FramesPerPoint = 10;
    private const int SlowBaseLevel = 1;
    private const int SlowFramesPerPoint = 50;

    /// <summary>The Recover skill's factor by its level, in tenths (ELF <c>0xFDCBC0</c>).</summary>
    private static readonly int[] RecoverSkillTenths = [10, 15, 20, 25];

    /// <summary>What a waker gives a second by its Recover skill (ELF <c>0xFDCDF0</c>).</summary>
    private static readonly int[] WakingPerSecond = [150, 225, 450];

    /// <summary>A rate that fills the whole bar within a millisecond.</summary>
    private const int WholeBarPerMinute = 1_000 * 60_000;

    private const int SnakeWakingDivisor = 5;

    /// <summary>The rate of a body that is awake.</summary>
    /// <param name="stamina">Stamina it holds.</param>
    /// <param name="motion">What it plays.</param>
    /// <param name="merylPerMinute">What Meryl gives it (<see cref="MerylRateOf"/>), zero without her.</param>
    /// <returns>Client points a minute.</returns>
    public static int AwakePerMinute(short stamina, ActorMotion motion, int merylPerMinute)
    {
        if (stamina <= 0)
        {
            return 0;
        }

        var own = motion switch
        {
            ActorMotion.BoxStill => BoxPerMinute,
            ActorMotion.MagazineRead or ActorMotion.MagazineReadSecond or ActorMotion.MagazineReadThird
                => MagazinePerMinute,
            _ => 0,
        };
        return own + merylPerMinute;
    }

    /// <summary>
    /// What Meryl gives the actors of her side near by: five times as much while she holds
    /// the SOP pose (state bit <c>0x16</c>, set by <c>NormalPlugin_HoldLinkPose</c>, ELF
    /// <c>0x41BB58</c>).
    /// </summary>
    /// <param name="motion">What she plays.</param>
    /// <returns>Client points a minute.</returns>
    public static int MerylRateOf(ActorMotion motion) =>
        motion == ActorMotion.SopLinkHold ? PosingMerylPerMinute : MerylPerMinute;

    /// <summary>What practice adds to a bar.</summary>
    /// <param name="sinceBlow">Milliseconds since something last took stamina.</param>
    /// <returns>Client points a minute.</returns>
    public static int PracticeRate(long sinceBlow) => sinceBlow >= PracticeWaitMilliseconds ? PracticePerMinute : 0;

    /// <summary>The rate of a body that is stunned or asleep.</summary>
    /// <param name="level">Its condition's level.</param>
    /// <param name="recoverSkillLevel">Level of its Recover skill, zero without it.</param>
    /// <param name="pace">How the rule has it recover.</param>
    /// <returns>Client points a minute, never zero.</returns>
    public static int KnockedOutPerMinute(int level, int recoverSkillLevel = 0, StaminaPace pace = StaminaPace.Normal)
    {
        var (baseLevel, framesPerPoint) = pace == StaminaPace.SlowWaking
            ? (SlowBaseLevel, SlowFramesPerPoint)
            : (BaseLevel, FramesPerPoint);

        // The client drops the fraction before it counts the frame.
        var perFrame = (Math.Clamp(level, 0, ActorConditionUtils.MaximumLevel) + baseLevel)
            * RecoverSkillTenths[Math.Clamp(recoverSkillLevel, 0, RecoverSkillTenths.Length - 1)] / 10;
        return perFrame * FramesPerMinute / framesPerPoint;
    }

    /// <summary>
    /// What a player playing the waking animation on a downed body adds to its bar
    /// (<c>PlayerAwake_WakeOrSearchState</c>, ELF <c>0x878DE0</c>): 150, 225 and 450 points a
    /// second by the waker's Recover skill, and the whole bar at once at its third level.
    /// </summary>
    /// <param name="recoverSkillLevel">Level of the waker's Recover skill, zero without it.</param>
    /// <param name="isSnake">Whether the waker is Sneaking's Snake, who gives a fifth of it.</param>
    /// <returns>Client points a minute.</returns>
    public static int WakingPerMinute(int recoverSkillLevel, bool isSnake)
    {
        if (recoverSkillLevel >= WakingPerSecond.Length)
        {
            return WholeBarPerMinute;
        }

        return WakingPerSecond[Math.Max(recoverSkillLevel, 0)] * 60 / (isSnake ? SnakeWakingDivisor : 1);
    }

    /// <summary>How long a sleeping device keeps a body down.</summary>
    /// <param name="recovery">What its bar takes to fill, in milliseconds.</param>
    /// <param name="pace">How the rule has it recover.</param>
    /// <returns>The measured time, or the bar's own under a rule that slows it.</returns>
    public static int DeviceSleepMilliseconds(int recovery, StaminaPace pace) =>
        pace == StaminaPace.SlowWaking
            ? Math.Max(recovery, ActorStunUtils.SleepDeviceMilliseconds)
            : ActorStunUtils.SleepDeviceMilliseconds;
}
