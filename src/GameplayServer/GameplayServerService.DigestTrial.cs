using System.Buffers;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The digest trial of the gameplay server: which key, if any, a datagram's tail
/// digest verifies under.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Unscrambles and verifies a copy of the frame, then applies the same
    /// unscrambling to the working buffer. The buffer is left
    /// header-unscrambled with its chain still on, which is the state the digest
    /// gate reads.
    /// </summary>
    /// <remarks>
    /// The trial copy lives on the stack: a frame is tried against one key and often
    /// two, and against every held key when its endpoint is new, so a heap copy per
    /// try was the receive path's largest allocation. A datagram larger than the
    /// protocol allows is copied to a rented buffer instead.
    /// </remarks>
    /// <param name="work">Frame to unscramble in place.</param>
    /// <param name="digestKey">Key the tail digest is verified with.</param>
    /// <returns>The header counter, or <c>null</c> when the digest gate fails.</returns>
    private static ushort? TryUnscrambleWith(byte[] work, uint digestKey)
    {
        byte[]? rented = null;
        var copy = work.Length <= UdpCommandConstants.MaximumDatagramSize
            ? stackalloc byte[UdpCommandConstants.MaximumDatagramSize]
            : rented = ArrayPool<byte>.Shared.Rent(work.Length);
        try
        {
            copy = copy[..work.Length];
            work.CopyTo(copy);
            var counter = FrameCryptoUtility.UnscrambleHeaderOnly(copy);
            if (!FrameCryptoUtility.VerifyTailDigest(copy, digestKey))
            {
                return null;
            }

            FrameCryptoUtility.UnscrambleHeaderOnly(work);
            return counter;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }
}
