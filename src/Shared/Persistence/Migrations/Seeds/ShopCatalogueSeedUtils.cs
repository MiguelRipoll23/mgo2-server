using System.Text;

namespace Mgo2Server.Shared.Persistence.Migrations.Seeds;

/// <summary>
/// Turns the embedded reward shop catalogue into the statements that insert it.
/// The rows are data rather than code, so they live in the JSON file beside this
/// class instead of in a migration of three thousand lines.
/// </summary>
internal static class ShopCatalogueSeedUtils
{
    private const string ResourceName = "ShopCatalogue.json";

    /// <summary>Quotes the document in the statements; the catalogue does not contain it.</summary>
    private const string Quote = "$catalogue$";

    /// <summary>Builds the statements that insert the slots and the items.</summary>
    public static string BuildInsertStatements()
    {
        var catalogue = ReadCatalogue();
        return $"""
            insert into shop_slots (gear_slot, name, info)
            select gear_slot, name, info
            from jsonb_to_recordset({Quote}{catalogue}{Quote}::jsonb -> 'slots')
                as slot(gear_slot integer, name text, info text);

            insert into shop_items (id, gear_slot, color, name, info, icon, cost)
            select id, gear_slot, color, name, info, icon, cost
            from jsonb_to_recordset({Quote}{catalogue}{Quote}::jsonb -> 'items')
                as item(id integer, gear_slot integer, color integer, name text, info text, icon integer, cost integer);
            """;
    }

    private static string ReadCatalogue()
    {
        using var stream = typeof(ShopCatalogueSeedUtils).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded resource {ResourceName} is missing");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
