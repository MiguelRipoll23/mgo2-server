using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Mgo2Server.Shared.Persistence.Entities;

/// <summary>
/// A bot seated in a gameplay-server room, and the side it plays on.
/// </summary>
/// <remarks>
/// <b>A bot is not a character, so it cannot be a roster row.</b>
/// <c>game_players</c> keys its rows by a character, and a bot is a name the room
/// gives a seat rather than a record of the <c>characters</c> table. Its seat is
/// kept here so a reader of the room — the companion site's game page — can list
/// every member of each side rather than only the humans. The gameplay server
/// owns the rows and restates them whenever its population changes.
/// </remarks>
[Table("game_bots")]
public sealed class GameBot
{
    /// <summary>Room the bot is seated in.</summary>
    [Column("game_id")]
    public int GameIdentifier { get; set; }

    /// <summary>Name the bot is shown under, unique within its room.</summary>
    [Column("name")]
    [MaxLength(16)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Side the bot plays on, encoded as <see cref="GamePlayer.Team"/> encodes a
    /// human's, or nothing while the bot has not been placed on one.
    /// </summary>
    [Column("team")]
    public short? Team { get; set; }

    /// <summary>Timestamp the seat was last stated at.</summary>
    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Room the bot is seated in.</summary>
    [ForeignKey(nameof(GameIdentifier))]
    public Game? Game { get; set; }
}
