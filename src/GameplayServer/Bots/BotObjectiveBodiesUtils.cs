using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What a bot's records carry while it plants or defuses the bomb, as a player's
/// client writes them.
/// </summary>
/// <remarks>
/// <b>Measured on the four Bomb replays</b> (SaveMGO matches 73773 to 73789). A plant
/// holds the bomb (<c>00 2E 00 00 01</c>) through the motions <c>0x046</c>,
/// <c>0x047</c> and <c>0x048</c>, about 0.4 s, 2.8 s and 0.5 s, on the idle state. A
/// defuse holds the coolant (<c>00 0C 00 00 00</c>) and writes the acting state
/// <c>70</c>, then <c>72</c> for as long as it sprays, with the point sprayed at.
/// </remarks>
public static class BotObjectiveBodiesUtils
{
    private const int PlantStartMilliseconds = 430;
    private const int PlantEndMilliseconds = 3_200;
    private const int SprayRaiseMilliseconds = 70;

    /// <summary>The item in a bot's hands, as its weapon record names it.</summary>
    /// <param name="body">The bot's body.</param>
    /// <returns>The item's identifier.</returns>
    public static byte HeldItemOf(BotBodyState body) => ActionOf(body) switch
    {
        RuleBotAction.Planting => (byte)ItemIdentifier.TimeBomb,
        RuleBotAction.Defusing => (byte)ItemIdentifier.Coolant,
        _ when body.Infiltration.IsPlacingTrap => (byte)body.Infiltration.Loadout.Trap,
        _ => (byte)body.Weapon,
    };

    /// <summary>The rounds that go with <see cref="HeldItemOf"/>.</summary>
    /// <param name="body">The bot's body.</param>
    /// <returns>The rounds: one bomb, no figure for coolant, a blade or empty hands.</returns>
    public static byte RoundsOf(BotBodyState body) => ActionOf(body) switch
    {
        RuleBotAction.Planting => 1,
        RuleBotAction.Defusing => 0,
        _ when body.Infiltration.IsPlacingTrap => (byte)body.Infiltration.TrapsLeft,
        _ when body.Infiltration.WearsBox => 0,
        _ when body.Weapon is WeaponIdentifier.None || BotWeaponUseUtils.IsBlade(body.Weapon) => 0,
        _ => (byte)Math.Clamp(body.MagazineRounds, 0, BotActorRecordUtils.CarriedAmmo),
    };

    /// <summary>The motion of a bot at work, or <c>null</c> for one that is not.</summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The motion.</returns>
    public static ActorMotion? MotionOf(BotBodyState body, long now) => ActionOf(body) switch
    {
        RuleBotAction.Planting => (now - body.Tactics.ActionStartedMilliseconds) switch
        {
            < PlantStartMilliseconds => ActorMotion.PlaceItemStart,
            < PlantEndMilliseconds => ActorMotion.PlaceItem,
            _ => ActorMotion.PlaceItemEnd,
        },
        RuleBotAction.Defusing => ActorMotion.Crouch,
        _ => null,
    };

    /// <summary>Bytes a motion appends to the position record: its variant, for the ones that set an item down.</summary>
    /// <param name="motion">The motion.</param>
    /// <returns>The count.</returns>
    public static int ExtraBytesOf(ActorMotion motion) =>
        motion is ActorMotion.PlaceItemStart or ActorMotion.PlaceItem or ActorMotion.PlaceItemEnd ? 1 : 0;

    /// <summary>The state of a bot that sprays coolant.</summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="origin">The stage's origin.</param>
    /// <returns>The nine-byte body.</returns>
    public static byte[] SprayState(BotBodyState body, long now, StageOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(body);
        var state = new byte[BotStateBodiesUtils.ActingBodyLength];
        state[0] = ActorActionUtils.FirstByteOf(
            now - body.Tactics.ActionStartedMilliseconds < SprayRaiseMilliseconds ? ActorAction.SprayStart : ActorAction.Spray);
        state[1] = BotBodyState.NoTarget;
        BotActorRecordUtils.WritePoint(state, 3, body.AimX, body.AimY, body.AimZ, origin);
        return state;
    }

    private static RuleBotAction ActionOf(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body.Tactics.Action;
    }
}
