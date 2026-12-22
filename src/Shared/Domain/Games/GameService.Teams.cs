using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Games;

/// <summary>
/// The team half of the game service: the roster slot each player occupies.
/// <para>
/// Nothing here assigns a team. Only the client knows which one it is on, so the
/// slot is reported to us — in the peer register (<c>0x4344</c>) and in the
/// player's own team change (<c>0x4440</c>) — and the roster is where it is kept
/// so a chat line can be narrowed to a team later.
/// </para>
/// </summary>
public sealed partial class GameService
{
    /// <summary>Returns the team slot of every joined player in a room, by character id; bots are left out.</summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Dictionary<int, short>> GetPlayerTeamsAsync(
        int gameIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GamePlayers
            .AsNoTracking()
            .Where(player => player.GameIdentifier == gameIdentifier && !player.IsBot)
            .ToDictionaryAsync(
                player => player.CharacterIdentifier,
                player => player.Team,
                cancellationToken);
    }

    /// <summary>
    /// Stores the team slot reported for one player of a room. A character that is
    /// not on the room's roster is not an error and not a row: the report is only
    /// ever about someone the room already holds.
    /// </summary>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="characterIdentifier">Character the slot was reported for.</param>
    /// <param name="team">Slot to store, encoded as the roster stores it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task SetPlayerTeamAsync(
        int gameIdentifier,
        int characterIdentifier,
        short team,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.GamePlayers
            .Where(player => player.GameIdentifier == gameIdentifier &&
                player.CharacterIdentifier == characterIdentifier)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(player => player.Team, team),
                cancellationToken);
    }

    /// <summary>
    /// Places a player who left the choice on Auto on the side holding fewer
    /// players, or on the side the client's tiebreak picks when both hold the same
    /// number. A Red or Blue choice reported afterwards (<c>0x4440</c>) overrides
    /// it; the assignment is the room's default for the player who picks neither.
    /// </summary>
    /// <remarks>
    /// <b>It is a balancing rule rather than a stored preference, because the
    /// client has no byte for Auto.</b> <c>0x4440</c> can only carry 1 or 2, so an
    /// absent choice is exactly the case this covers. A tie is the client's own
    /// tiebreak: its picker advances the shared LCG and takes the new state's low
    /// bit, so neither side wins a tie by position. The joining row is left out of
    /// both counts, since it was inserted on the first side before this runs.
    /// Bots are left out too, except that a room whose bots hold one team against
    /// the players keeps its players together.
    /// </remarks>
    /// <param name="gameIdentifier">Identifier of the room.</param>
    /// <param name="characterIdentifier">Character to place.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task AssignBalancedTeamAsync(
        int gameIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var others = await context.GamePlayers
            .AsNoTracking()
            .Where(player => player.GameIdentifier == gameIdentifier &&
                player.CharacterIdentifier != characterIdentifier)
            .Select(player => new { player.Team, player.IsBot })
            .ToListAsync(cancellationToken);

        var humans = others.Where(player => !player.IsBot).Select(player => player.Team).ToList();
        var botSides = others.Where(player => player.IsBot).Select(player => player.Team).Distinct().ToList();
        var side = TeamBalanceUtils.PlayersVersusBotsSide(humans, botSides)
            ?? TeamBalanceUtils.ChooseSide(humans.Count(team => team == 0), humans.Count(team => team == 1));

        await context.GamePlayers
            .Where(player => player.GameIdentifier == gameIdentifier &&
                player.CharacterIdentifier == characterIdentifier)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(player => player.Team, (short)side),
                cancellationToken);
    }
}
