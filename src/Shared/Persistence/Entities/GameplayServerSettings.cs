using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Mgo2Server.Shared.Persistence.Entities;

/// <summary>
/// The game settings of one dedicated gameplay server: the values its deployment
/// starts it with, and the ones a player changed from the web.
/// </summary>
[Table("gameplay_server_settings")]
public sealed class GameplayServerSettings
{
    /// <summary>Character the gameplay server plays as, which names the instance: the hosts share one account, and each has a character of its own.</summary>
    [Key]
    [Column("character_name")]
    [MaxLength(32)]
    public required string CharacterName { get; set; }

    /// <summary>Name of the room the server publishes, for the notice and the web.</summary>
    [Column("room_name")]
    [MaxLength(16)]
    public string RoomName { get; set; } = string.Empty;

    /// <summary>Name of the lobby the server publishes its room in; only some lobbies' servers may be edited from the web.</summary>
    [Column("lobby_name")]
    [MaxLength(32)]
    public string LobbyName { get; set; } = string.Empty;

    /// <summary>
    /// The settings the deployment starts the server with, as a JSON object of
    /// setting name to value. Rewritten by the server at each start.
    /// </summary>
    [Column("defaults", TypeName = "jsonb")]
    public string Defaults { get; set; } = "{}";

    /// <summary>
    /// The settings changed from the web, as a JSON object of setting name to value.
    /// A setting absent here keeps its default.
    /// </summary>
    [Column("overrides", TypeName = "jsonb")]
    public string Overrides { get; set; } = "{}";

    /// <summary>Raised on every change from the web; a server restarts only onto a newer one.</summary>
    [Column("revision")]
    public int Revision { get; set; }

    /// <summary>Account that last changed the settings from the web, or null when nobody has.</summary>
    [Column("updated_by_account_id")]
    public int? UpdatedByAccountIdentifier { get; set; }

    /// <summary>When the settings were last changed from the web.</summary>
    [Column("updated_at")]
    public DateTimeOffset? UpdatedAt { get; set; }
}
