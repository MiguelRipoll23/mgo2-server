using System.Text;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>
/// The records only an external spectator exchanges with this host. No game client is ever
/// written one: they carry what a client learns from its lobby connection instead.
/// </summary>
public static class SpectatorRecordBodiesUtils
{
    /// <summary>
    /// Identifier of the spectator records. It is a sequenced record, so it is numbered,
    /// answered and written again like the room's own, and no game record uses the value.
    /// </summary>
    public const ushort Identifier = 0x17f0;

    /// <summary>First byte of the record that says the room was emptied and its state is gone.</summary>
    public const byte RoomResetOperation = 0x00;

    /// <summary>First byte of the record that carries a typed chat line.</summary>
    public const byte ChatLineOperation = 0x01;

    /// <summary>First byte of the spectator's proof.</summary>
    public const byte ProofOperation = 0x10;

    private const int ChatHeaderLength = 6;
    private const int MaximumTextLength = 200;

    /// <summary>The record that tells a spectator to forget the room it was following.</summary>
    public static byte[] RoomReset() => [RoomResetOperation];

    /// <summary>A chat line: the channel digit, the speaker's character id and the text in UTF-8.</summary>
    /// <param name="channelDigit">Channel digit the line was sent on.</param>
    /// <param name="characterIdentifier">Character that wrote it.</param>
    /// <param name="text">Text of the line.</param>
    public static byte[] ChatLine(byte channelDigit, int characterIdentifier, string text)
    {
        var encoded = Encoding.UTF8.GetBytes(text);
        var length = Math.Min(encoded.Length, MaximumTextLength);
        var body = new byte[ChatHeaderLength + length];
        body[0] = ChatLineOperation;
        body[1] = channelDigit;
        BinaryUtility.WriteUInt32LittleEndian(body, 2, (uint)characterIdentifier);
        encoded.AsSpan(0, length).CopyTo(body.AsSpan(ChatHeaderLength));
        return body;
    }

    /// <summary>The proof a record carries, or an empty span when it is not one.</summary>
    /// <param name="body">Body of the record.</param>
    public static ReadOnlySpan<byte> ProofOf(ReadOnlySpan<byte> body) =>
        body.Length > 1 && body[0] == ProofOperation ? body[1..] : [];
}
