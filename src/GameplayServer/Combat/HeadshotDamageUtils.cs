using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Combat;

/// <summary>
/// Whether a headshot ends its victim outright or only takes the points its
/// damage word carries, by the weapon that fired it.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured over the three reference matches</b> (<c>.pcapngs/pcapng1</c>–<c>3</c>),
/// every <c>0x12</c> record against the kill feed that follows it:
/// </para>
/// <list type="bullet">
/// <item>
/// The OPERATOR (<c>0x03</c>) and the SIG GSR (<c>0x07</c>) write 85–169 points, and
/// the victim survives the first: <c>pcapng2</c> t+274.24 and 274.61 write 125 and 126
/// on slot 15 and the feed follows the second; t+344.36 and 345.32 write 102 and 101
/// on slot 18 and only the third, at 348.46, is fed; <c>pcapng3</c> t+14.65 writes 169
/// on slot 20 and it is killed by the next headshot at 16.96.
/// </item>
/// <item>
/// The M4 (<c>0x18</c>), AK102 (<c>0x19</c>), XM8 (<c>0x1F</c>) and every other
/// weapon seen kill with one, even when the word reads 211–224: <c>pcapng1</c>
/// t+175.69 writes 224 on a victim at 250 and the feed lands on the same beat.
/// </item>
/// </list>
/// <para>
/// No other handgun's headshot is in the captures, so every weapon but the two
/// measured keeps the whole bar.
/// </para>
/// </remarks>
public static class HeadshotDamageUtils
{
    /// <summary>Whether a headshot from this weapon takes the whole bar.</summary>
    /// <param name="weapon">The weapon id the damage record carries.</param>
    /// <returns><c>false</c> for a weapon whose headshot takes only its points.</returns>
    public static bool TakesWholeBar(byte weapon) => (WeaponIdentifier)weapon is not (
        WeaponIdentifier.Operator or WeaponIdentifier.SigGsr);
}
