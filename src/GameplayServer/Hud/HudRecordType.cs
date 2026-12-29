namespace Mgo2Server.GameplayServer.Hud;

/// <summary>
/// The first byte of a record on the HUD channel (<c>0x1A58</c>), as
/// <c>HudChannel_DrainRecords</c> (ELF <c>0xB344A8</c>) reads it. The client ignores
/// <c>0x08</c>, <c>0x0F</c>–<c>0x12</c>, <c>0x14</c> and <c>0x1A</c>–<c>0x1C</c>, and drops
/// everything above <c>0x29</c>.
/// </summary>
public enum HudRecordType : byte
{
    /// <summary><c>&lt;slot&gt;</c>: the kill log's line for a player who joined.</summary>
    PlayerJoined = 0x00,

    /// <summary><c>&lt;slot&gt; &lt;macro&gt; 02</c>: a client asks for its radio macro.</summary>
    ChatMacroRequest = 0x01,

    /// <summary>The host's confirmation of <see cref="ChatMacroRequest"/>.</summary>
    ChatMacro = 0x02,

    /// <summary><c>&lt;text, 0x80 bytes&gt; &lt;slot&gt;</c>: a line of the chat log.</summary>
    Text = 0x03,

    /// <summary>A client asks for <see cref="Text"/>, which it shows only once the host sends it.</summary>
    TextRequest = 0x04,

    /// <summary><c>&lt;time, u32&gt;</c>: a "FRIENDLY FIRE" line in the kill log. No client writes it.</summary>
    FriendlyFireLine = 0x05,

    /// <summary>The request form of <see cref="FriendlyFireLine"/>.</summary>
    FriendlyFireLineRequest = 0x06,

    /// <summary><c>&lt;time, u32&gt;</c>: an empty line in the kill log. No client writes it.</summary>
    SeparatorLine = 0x07,

    /// <summary><c>&lt;name, 16 bytes&gt; &lt;team&gt;</c>: the kill log's line for a player who left.</summary>
    PlayerLeft = 0x09,

    /// <summary><c>&lt;killer&gt; &lt;victim&gt; &lt;weapon&gt;</c>: a kill line. The operations stream carries kills instead.</summary>
    KillLine = 0x0A,

    /// <summary><c>&lt;attacker&gt; &lt;victim&gt; &lt;weapon&gt;</c>: a knock-out line.</summary>
    KnockoutLine = 0x0B,

    /// <summary><c>&lt;attacker&gt; &lt;victim&gt; &lt;weapon&gt; &lt;variant&gt;</c>: a kill line with another icon.</summary>
    SpecialKillLine = 0x0C,

    /// <summary><c>&lt;slot&gt;</c>: a line with only the player's name. No client writes it.</summary>
    NameLineRequest = 0x0D,

    /// <summary>The host's form of <see cref="NameLineRequest"/>.</summary>
    NameLine = 0x0E,

    /// <summary><c>&lt;slot&gt;</c>: the player bought an SOP destabilizer.</summary>
    DestabilizerBought = 0x13,

    /// <summary><c>&lt;slot&gt;</c>: the player planted it.</summary>
    DestabilizerPlanted = 0x15,

    /// <summary><c>&lt;slot&gt;</c>: the player carrying it was defeated.</summary>
    DestabilizerCarrierDefeated = 0x16,

    /// <summary><c>&lt;slot&gt;</c>: it was removed.</summary>
    DestabilizerRemoved = 0x17,

    /// <summary><c>&lt;slot&gt;</c>: who holds the stage's Patriot, or <c>F0</c> once it is dropped.</summary>
    PatriotHolder = 0x18,

    /// <summary><c>&lt;slot&gt;</c>: who holds the stage's Thor, or <c>F0</c> once it is dropped.</summary>
    ThorHolder = 0x19,

    /// <summary><c>&lt;HUD text id&gt;</c>: why the round is over.</summary>
    RoundOverReason = 0x1D,

    /// <summary><c>&lt;slot&gt;</c>: the player's character speaks the line its chat text holds.</summary>
    ChatVoice = 0x1E,

    /// <summary><c>&lt;attacker&gt; &lt;victim&gt;</c>: a kill log line only the attacker's team sees.</summary>
    TeamOnlyLine = 0x1F,

    /// <summary><c>&lt;x, s16&gt; &lt;z, s16&gt; &lt;slot&gt;</c>: a place marked on the team's maps, in tens of units.</summary>
    TeamMapMark = 0x20,

    /// <summary>The same as <see cref="TeamMapMark"/>, for everybody's maps.</summary>
    MapMark = 0x21,

    /// <summary><c>&lt;slot&gt;</c>: the player opened a screen that hides the game.</summary>
    ScreenOpened = 0x22,

    /// <summary><c>&lt;slot&gt;</c>: the player closed it.</summary>
    ScreenClosed = 0x23,

    /// <summary><c>&lt;slot&gt; &lt;owner identifier, u32&gt;</c>: Combat Training's end, with the player's own identifier.</summary>
    TrainingOwner = 0x24,

    /// <summary><c>&lt;slot&gt;</c>: tells one player "Headshots Only" after a hit that was not one.</summary>
    HeadshotsOnly = 0x25,

    /// <summary><c>&lt;track&gt;</c>: the music Snake plays in Sneaking, <c>00</c> for none.</summary>
    SnakeMusic = 0x26,

    /// <summary><c>&lt;slot&gt;</c>: the player sent a text message, which the host counts.</summary>
    TextMessageSent = 0x27,

    /// <summary>A client asks for <see cref="Streak"/> about its own player.</summary>
    StreakRequest = 0x28,

    /// <summary><c>&lt;slot&gt; &lt;kind&gt; &lt;count&gt;</c>: a streak notice of kills (1), headshots (2) or deaths (3).</summary>
    Streak = 0x29,
}
