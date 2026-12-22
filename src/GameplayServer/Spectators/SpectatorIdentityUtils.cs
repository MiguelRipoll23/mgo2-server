using System.Security.Cryptography;
using System.Text;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>
/// Tells an external spectator's handshake from a player's, and checks the proof that the
/// spectator is the web backend.
/// </summary>
/// <remarks>
/// A spectator opens the session a joining client opens: the same handshake record, the same
/// keys and the same framing. Two things set it apart. Its handshake states a mode no client
/// writes (a joiner writes 2, a host 1), and its first keyed record is a proof that it holds
/// the key the web and the servers share. The room is written to it only after that proof,
/// because a spectator sees both sides' positions.
/// </remarks>
public static class SpectatorIdentityUtils
{
    /// <summary>Handshake mode an external spectator states.</summary>
    public const ushort HandshakeMode = 0x5350;

    private const string ProofLabel = "mgo2-external-spectator";

    /// <summary>Whether a handshake was written by an external spectator.</summary>
    /// <param name="handshake">Handshake as parsed.</param>
    public static bool IsSpectator(HandshakeBody handshake) => handshake.Mode == HandshakeMode;

    /// <summary>Checks a proof against the one this server computes.</summary>
    /// <param name="serviceKey">Key the web and the servers share.</param>
    /// <param name="spectatorCounterBase">Counter base of the spectator's handshake.</param>
    /// <param name="hostCounterBase">Counter base of this host's handshake.</param>
    /// <param name="proof">Proof the spectator sent.</param>
    /// <returns><c>true</c> when the spectator holds the key.</returns>
    public static bool IsValidProof(
        string serviceKey,
        uint spectatorCounterBase,
        uint hostCounterBase,
        ReadOnlySpan<byte> proof)
    {
        var label = Encoding.ASCII.GetBytes(ProofLabel);
        var content = new byte[label.Length + (2 * sizeof(uint))];
        label.CopyTo(content, 0);
        BinaryUtility.WriteUInt32LittleEndian(content, label.Length, spectatorCounterBase);
        BinaryUtility.WriteUInt32LittleEndian(content, label.Length + sizeof(uint), hostCounterBase);
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(serviceKey), content);
        return CryptographicOperations.FixedTimeEquals(expected, proof);
    }
}
