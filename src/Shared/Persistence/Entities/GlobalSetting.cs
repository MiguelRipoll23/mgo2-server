using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Mgo2Server.Shared.Persistence.Entities;

/// <summary>
/// One setting of the whole game that the staff changed from the web or Discord. A setting with no
/// row here keeps the default the server is built with.
/// </summary>
[Table("global_settings")]
public sealed class GlobalSetting
{
    /// <summary>Name of the setting, as the web sends it.</summary>
    [Key]
    [Column("name")]
    [MaxLength(64)]
    public required string Name { get; set; }

    /// <summary>Whether the setting is on.</summary>
    [Column("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Account that last changed the setting, or null when it was changed from Discord.</summary>
    [Column("updated_by_account_id")]
    public int? UpdatedByAccountIdentifier { get; set; }

    /// <summary>When the setting was last changed.</summary>
    [Column("updated_at")]
    public DateTimeOffset UpdatedAt { get; set; }
}
