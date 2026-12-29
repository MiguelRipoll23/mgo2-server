using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>Changing the gender of an existing character.</summary>
public sealed partial class CharacterService
{
    /// <summary>
    /// Gives a character the other body: face, clothing and accessories go back to the
    /// plain ones, and the saved gear sets, which name pieces of the old body, are
    /// removed. The voice pitch stays.
    /// </summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="gender">Gender index to change to.</param>
    /// <param name="voice">Voice index the character speaks with from now on.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns><c>false</c> when the character has no appearance or that gender already.</returns>
    public async Task<bool> ChangeGenderAsync(
        int characterIdentifier,
        int gender,
        int voice,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var appearance = await context.CharacterAppearances
            .FirstOrDefaultAsync(row => row.CharacterIdentifier == characterIdentifier, cancellationToken);
        if (appearance is null || appearance.Gender == gender)
        {
            return false;
        }

        PlainAppearanceUtils.Apply(appearance);
        appearance.Gender = gender;
        appearance.Voice = voice;
        await context.SaveChangesAsync(cancellationToken);

        await context.CharacterGearSets
            .Where(gearSet => gearSet.CharacterIdentifier == characterIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
