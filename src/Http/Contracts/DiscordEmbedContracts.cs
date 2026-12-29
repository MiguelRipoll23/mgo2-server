using System.Text.Json.Serialization;

namespace Mgo2Server.Http.Contracts;

/// <summary>Body of a channel message that carries one card.</summary>
/// <param name="Embeds">The card.</param>
/// <param name="AllowedMentions">Mentions the message may ping, which are none.</param>
public sealed record DiscordChannelCardBody(
    [property: JsonPropertyName("embeds")] List<DiscordEmbed> Embeds,
    [property: JsonPropertyName("allowed_mentions")] DiscordAllowedMentions AllowedMentions);

/// <summary>A rich card of a Discord message.</summary>
/// <param name="Title">Title of the card.</param>
/// <param name="Description">Text under the title.</param>
/// <param name="Color">Color of its edge, as 0xRRGGBB.</param>
/// <param name="Fields">Labelled values.</param>
/// <param name="Footer">Small text at its foot.</param>
/// <param name="Timestamp">Moment shown beside the footer, in ISO 8601.</param>
public sealed record DiscordEmbed(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("color")] int Color,
    [property: JsonPropertyName("fields")] List<DiscordEmbedField> Fields,
    [property: JsonPropertyName("footer")] DiscordEmbedFooter Footer,
    [property: JsonPropertyName("timestamp")] DateTimeOffset Timestamp);

/// <summary>One labelled value of a card.</summary>
/// <param name="Name">Label.</param>
/// <param name="Value">Value, which Discord refuses empty.</param>
/// <param name="Inline">Whether it shares its row with its neighbours.</param>
public sealed record DiscordEmbedField(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("inline")] bool Inline = true);

/// <summary>Small text at the foot of a card.</summary>
/// <param name="Text">The text.</param>
public sealed record DiscordEmbedFooter([property: JsonPropertyName("text")] string Text);
