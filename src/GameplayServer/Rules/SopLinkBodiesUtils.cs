using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The body that names the room's SOP links: the class-<c>0x00</c> record of object
/// <c>0x261</c> (<c>0x0a61</c> and its sibling <c>0x0261</c>).
/// </summary>
/// <remarks>
/// <para>
/// <b>Groups of <c>&lt;link&gt; &lt;slots…&gt; FE</c>, closed by one more <c>FE</c>.</b>
/// The client's reader first puts every slot on its own and then applies the groups, so a
/// player on its own is left out. <c>19 01 04 FE 18 02 03 05 FE FE</c> is two links;
/// <c>18 05 06 FE FF 07 FE FE</c> is one, with slot 7 down.
/// </para>
/// <para>
/// The groups follow the first slot each one holds, and the slots ascend, which is the
/// order the game's own host writes them in.
/// </para>
/// </remarks>
public static class SopLinkBodiesUtils
{
    /// <summary>Slots of the room's player table.</summary>
    public const int SlotCount = 24;

    /// <summary>The first number a shared link takes; below it a number is a slot on its own.</summary>
    public const byte FirstSharedLink = 0x18;

    /// <summary>The last number a shared link takes.</summary>
    public const byte LastSharedLink = 0x3f;

    /// <summary>The link of a player that is down or has not spawned: none at all.</summary>
    public const byte NoLink = 0xff;

    /// <summary>The byte that ends a group, and the list.</summary>
    public const byte ListEnd = 0xfe;

    /// <summary>The pose byte of the held link pose, on the head whose stance bits are zero.</summary>
    private const byte HeldPoseBits = 0x08;

    /// <summary>The list of a room where nobody is linked and nobody is down.</summary>
    public static byte[] Empty => [ListEnd];

    /// <summary>
    /// The state record's body of an actor in the link action, a player's or a bot's:
    /// <c>25 FF 00</c>, always the three-byte form.
    /// </summary>
    public static byte[] ActionBody => [ActorActionUtils.FirstByteOf(ActorAction.SopLink, acting: false), 0xff, 0x00];

    /// <summary>Whether an actor's state body is the link action.</summary>
    /// <param name="body">The class-<c>0x01</c> body.</param>
    /// <returns><c>true</c> when it is.</returns>
    public static bool IsAction(ReadOnlySpan<byte> body) => body.SequenceEqual(ActionBody);

    /// <summary>
    /// Whether a position body is in the held pose that links: the client's movement
    /// action <c>0x40</c>, which <c>0x3F</c> leads into and <c>0x41</c> leaves.
    /// </summary>
    /// <remarks>
    /// The action's low three bits are the head's top three and the rest is the pose
    /// byte's low four, under the three bits that say which of the client's action groups
    /// it belongs to; zero is movement. So the pose is the pair <c>01 08</c>.
    /// </remarks>
    /// <param name="body">The class-<c>0x02</c> body.</param>
    /// <returns><c>true</c> when it is.</returns>
    public static bool IsHeldPose(ReadOnlySpan<byte> body) =>
        body.Length >= ActorPoseUtils.MinimumBodyLength
        && body[0] >> ActorPoseUtils.StanceShift == 0
        && (body[1] & ~ActorPoseUtils.RunningBit) == HeldPoseBits;

    /// <summary>Builds the list.</summary>
    /// <param name="links">Each slot's link, indexed by slot; a slot on its own holds its own number.</param>
    /// <returns>The record body.</returns>
    public static byte[] Build(ReadOnlySpan<byte> links)
    {
        var body = new List<byte>(SlotCount + 4);
        for (var slot = 0; slot < links.Length; slot++)
        {
            var link = links[slot];
            if (link < FirstSharedLink || links[..slot].Contains(link))
            {
                continue;
            }

            body.Add(link);
            for (var member = slot; member < links.Length; member++)
            {
                if (links[member] == link)
                {
                    body.Add((byte)member);
                }
            }

            body.Add(ListEnd);
        }

        body.Add(ListEnd);
        return [.. body];
    }
}
