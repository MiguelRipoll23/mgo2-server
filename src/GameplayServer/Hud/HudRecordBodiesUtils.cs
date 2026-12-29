using System.Text;

namespace Mgo2Server.GameplayServer.Hud;

/// <summary>The bodies of the HUD channel's records (<see cref="HudRecordType"/>).</summary>
public static class HudRecordBodiesUtils
{
    /// <summary>Length of a chat text line: the type, the text and the slot.</summary>
    public const int TextLength = 1 + 0x80 + 1;

    private const int NameLength = 16;
    private const int StreakLength = 4;

    /// <summary>A record that names one player.</summary>
    /// <param name="type">The record's type.</param>
    /// <param name="slot">The player's slot.</param>
    /// <returns>The body.</returns>
    public static byte[] OfPlayer(HudRecordType type, byte slot) => [(byte)type, slot];

    /// <summary>The line that says why the round is over (<c>HudNotice_Tick</c>, ELF <c>0xB9D1E0</c>).</summary>
    /// <param name="text">The HUD text's id.</param>
    /// <returns>The body.</returns>
    public static byte[] RoundOverReason(byte text) => [(byte)HudRecordType.RoundOverReason, text];

    /// <summary>Whether a body is a client's request for its player's streak notice.</summary>
    /// <param name="body">The body.</param>
    /// <returns><c>true</c> when it is.</returns>
    public static bool IsStreakRequest(ReadOnlySpan<byte> body) =>
        body.Length == StreakLength && body[0] == (byte)HudRecordType.StreakRequest;

    /// <summary>A streak notice.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="kind">What the streak is of.</param>
    /// <param name="count">Its length.</param>
    /// <returns>The body.</returns>
    public static byte[] Streak(byte slot, byte kind, byte count) => [(byte)HudRecordType.Streak, slot, kind, count];

    /// <summary>The line for a player who left. It names the player, whose slot is empty by then.</summary>
    /// <param name="name">The player's name.</param>
    /// <param name="team">The player's team, which colours the name.</param>
    /// <returns>The body.</returns>
    public static byte[] PlayerLeft(string name, byte team)
    {
        ArgumentNullException.ThrowIfNull(name);

        var body = new byte[1 + NameLength + 1];
        body[0] = (byte)HudRecordType.PlayerLeft;
        var bytes = Encoding.UTF8.GetBytes(name);
        bytes.AsSpan(0, Math.Min(bytes.Length, NameLength)).CopyTo(body.AsSpan(1));
        body[^1] = team;
        return body;
    }

    /// <summary>The host's form of a client's chat text (<c>HudChat_OnText</c>, ELF <c>0xB62210</c>).</summary>
    /// <param name="request">The client's body.</param>
    /// <returns>The same body as <see cref="HudRecordType.Text"/>.</returns>
    public static byte[] ConfirmText(ReadOnlySpan<byte> request) =>
        [(byte)HudRecordType.Text, .. request[1..]];
}
