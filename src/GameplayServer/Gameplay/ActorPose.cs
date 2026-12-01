namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// The pose a position body carries: its stance, whether the actor is in play,
/// and the second byte's running and moving bits with the animation field between
/// them.
/// </summary>
/// <remarks>
/// <b>The second byte is a pose byte before it is a flag byte.</b> <c>0x00</c>
/// is a body that is not going anywhere, <c>0x01</c> one that moves and
/// <c>0x81</c> one that moves at its full gait — measured over every
/// <c>.pcapngs/actions</c> capture, a client's <c>41 81</c>, <c>61 81</c>,
/// <c>c1 81</c> and <c>e1 81</c> move on 94–100% of beats, its <c>41 01</c>,
/// <c>61 01</c> and <c>c1 01</c> on 99% at about half the speed, and its
/// <c>41 00</c> and <c>61 00</c> on 1–12%. It says nothing about a weapon: a
/// body aims and fires on <c>21 00</c>. The bits between them are the
/// upper-body animation the client draws for a blow, a throw or a box being
/// carried (<see cref="ActorAnimation"/>). This record keeps that field as
/// <see cref="Animation"/> rather than pretending its spare bits are all flags.
/// </remarks>
/// <param name="Stance">The stance the head byte names.</param>
/// <param name="Active">Whether the head's active bit is set.</param>
/// <param name="Running">Whether the second byte's <c>0x80</c> bit, the full gait, is set.</param>
/// <param name="Moving">Whether the second byte's <c>0x01</c> bit, a body on the move, is set.</param>
/// <param name="Animation">
/// The second byte's bits <c>0x02</c> to <c>0x40</c>; an unnamed value keeps its
/// raw byte in this field.
/// </param>
public readonly record struct ActorPose(
    ActorStance Stance,
    bool Active,
    bool Running,
    bool Moving,
    ActorAnimation Animation);
