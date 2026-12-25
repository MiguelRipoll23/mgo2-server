using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The state record a bot's actor block carries: the three-byte standing form,
/// or the nine-byte acting form when it aims, fires or is held.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured on the replays of real players.</b> A body with no target writes
/// <c>00 FF 00</c>. One that takes aim writes <c>42</c> for a tenth of a second and
/// <c>44</c> from there on, and each round is one beat of <c>46</c> and two of
/// <c>47</c>. The actions are <see cref="ActorAction"/>.
/// </para>
/// <para>
/// <b>The target names a hit, not an aim.</b> The client writes the slot and <c>1</c> on
/// a beat whose round struck somebody (<c>Player_SendStateRecord</c>, <c>0x811540</c>),
/// and <c>FF 00</c> on most others. What points the gun is the aim point.
/// </para>
/// <para>
/// <b>The acting form is written only while an enemy is held.</b> The capture
/// writes the standing <c>00 FF 00</c> on about eight beats in ten, its walking
/// bots included, where this host wrote the acting form whenever a bot moved —
/// a bot aiming down every corridor it patrolled.
/// </para>
/// </remarks>
public static class BotStateBodiesUtils
{
    /// <summary>Length of the standing state body.</summary>
    public const int StandingBodyLength = 3;

    /// <summary>Length of the acting state body.</summary>
    public const int ActingBodyLength = 9;

    /// <summary>How long the weapon takes to come up, in milliseconds.</summary>
    private const int RaiseMilliseconds = 100;

    /// <summary>How long the weapon kicks behind a round, in milliseconds.</summary>
    private const int KickMilliseconds = 90;

    /// <summary>
    /// Builds one actor's state body for this beat.
    /// </summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="fireBeat">Whether a round leaves its weapon this tick.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="origin">Origin of the stage, which the aim point is written from.</param>
    /// <returns>The three- or nine-byte body.</returns>
    public static byte[] Build(BotBodyState body, bool fireBeat, long now, StageOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(body);

        // A reload is the capture's nine-byte `0x4B ...` run; the beat behind it is
        // the three-byte `0x48 FF 00` recovery.
        if (body.ReloadUntilMilliseconds > now)
        {
            return BuildReloading(body, origin);
        }

        if (body.RecoverUntilMilliseconds > now)
        {
            return
            [
                ActorActionUtils.FirstByteOf(ActorAction.Recover),
                BotBodyState.NoTarget,
                0x00,
            ];
        }

        if (body.Tactics.Action == Rules.RuleBotAction.Defusing && !body.IsDead)
        {
            return BotObjectiveBodiesUtils.SprayState(body, now, origin);
        }

        if (BotSimulationService.IsLinking(body, now))
        {
            return Rules.SopLinkBodiesUtils.ActionBody;
        }

        // A body a client's position grab holds stands on `00 ff 00`, which is what
        // the working host drops its victim's state to on the grab's first beat
        // (`cqc.pcapng` t+61.60, `CqcGrabUtils`).
        if (body.HeldPose is not null
            || (body.TargetSlot == BotBodyState.NoTarget && body.HeldBySlot == BotBodyState.NoTarget))
        {
            return
            [
                ActorActionUtils.FirstByteOf(ActorAction.Idle, acting: false),
                BotBodyState.NoTarget,
                0x00,
            ];
        }

        // A body a client holds writes the aim form with `0xff` for the target and
        // a zero trigger — the capture's `42 ff 00 63 08 8c 00 d8 07` for the
        // whole of its grab, after the one standing `00 ff 00` beat that opens it.
        var held = body.HeldBySlot != BotBodyState.NoTarget;
        var action = ActorAction.Aim;
        if (held)
        {
            action = ActorAction.RaiseWeapon;
        }
        else if (fireBeat)
        {
            action = ActorAction.Fire;
        }
        else if (now - body.LastShotMilliseconds < KickMilliseconds)
        {
            action = ActorAction.FireBeat;
        }
        else if (now - body.Tactics.OnTargetSinceMilliseconds < RaiseMilliseconds)
        {
            action = ActorAction.RaiseWeapon;
        }

        // A killer goes on naming the body it put down until the feed has gone out
        // (`BotBodyState.KillAimSlot`).
        var struck = !held && (body.StruckThisBeat
            || (now < body.KillAimUntilMilliseconds && body.KillAimSlot == body.TargetSlot));
        var state = new byte[ActingBodyLength];
        state[0] = ActorActionUtils.FirstByteOf(action, acting: true);
        state[1] = struck ? body.TargetSlot : BotBodyState.NoTarget;
        state[2] = (byte)(struck ? 1 : 0);
        BotActorRecordUtils.WritePoint(state, 3, body.AimX, body.AimY, body.AimZ, origin);
        return state;
    }

    /// <summary>
    /// The nine-byte reload body: the <c>0x4B</c> action, no target, and the point
    /// the body is looking at while it reloads.
    /// </summary>
    /// <param name="body">The reloading body.</param>
    /// <param name="origin">Origin of the stage.</param>
    /// <returns>The nine-byte body.</returns>
    private static byte[] BuildReloading(BotBodyState body, StageOrigin origin)
    {
        var state = new byte[ActingBodyLength];
        state[0] = ActorActionUtils.FirstByteOf(ActorAction.Reload);
        state[1] = BotBodyState.NoTarget;
        state[2] = 0x00;
        BotActorRecordUtils.WritePoint(state, 3, body.AimX, body.AimY, body.AimZ, origin);
        return state;
    }
}
