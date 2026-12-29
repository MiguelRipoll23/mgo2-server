using Mgo2Server.Shared.Domain;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Owns the Tournament places a character holds before it has a team. A
/// reservation is a registration row with no team, which is why the two are one
/// table: a place becomes a registration when a team is submitted, and until
/// then it is the same claim with a null team.
/// <para>
/// A place belongs to an event, and the event's own schedule decides whether it
/// is still live — so a place can only be held in an event somebody published,
/// and capacity is counted per event, because two events running at once each
/// have their own field and neither fills the other's.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="scheduleService">Service that resolves a named event to its schedule.</param>
/// <param name="options">Event configuration.</param>
public sealed class TournamentRegistrationService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    EventScheduleService scheduleService,
    IOptions<EventOptions> options)
    : DomainService(contextFactory)
{
    /// <summary>Takes a place in an event for one character.</summary>
    /// <param name="characterIdentifier">Character asking.</param>
    /// <param name="eventIdentifier">Event it is asking to enter.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What happened.</returns>
    public async Task<TournamentReserveOutcome> ReserveAsync(
        int characterIdentifier,
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifier <= 0)
        {
            return TournamentReserveOutcome.CharacterMissing;
        }

        // The event a client names is resolved before anything is written, so a
        // place is never held in an event that does not exist, is unpublished,
        // or whose window is shut.
        var schedule = await scheduleService.FindOpenAsync(
            eventIdentifier,
            EventConstants.TournamentRegistrationSelector,
            cancellationToken);
        if (schedule is null)
        {
            return TournamentReserveOutcome.EventUnavailable;
        }

        var now = DateTimeOffset.UtcNow;
        await using var context = await CreateContextAsync(cancellationToken);

        var experience = await context.Characters
            .Where(character => character.Identifier == characterIdentifier)
            .Select(character => (int?)character.Experience)
            .FirstOrDefaultAsync(cancellationToken);
        if (experience is null)
        {
            return TournamentReserveOutcome.CharacterMissing;
        }

        var level = LevelUtils.CalculateLevel(experience.Value);
        if (!TournamentRegistrationUtils.IsLevelEligible(level, options.Value))
        {
            return TournamentReserveOutcome.LevelNotEligible;
        }

        var live = await FindLiveRowsAsync(context, cancellationToken);
        var existing = live.FirstOrDefault(row => row.CharacterIdentifier == characterIdentifier);
        if (existing is not null)
        {
            // A retry of the event the character already holds is the same
            // request, not a second place.
            return existing.EventIdentifier == eventIdentifier
                ? TournamentReserveOutcome.AlreadyReserved
                : TournamentReserveOutcome.ReservedElsewhere;
        }

        // The field being filled is this event's, not the server's.
        var capacity = TournamentRegistrationUtils.PlaceCapacity(
            EventScheduleService.TeamCapacityOf(schedule));
        var taken = live
            .Where(row => row.EventIdentifier == eventIdentifier)
            .Select(row => row.SlotIndex)
            .ToList();
        if (taken.Count >= capacity)
        {
            return TournamentReserveOutcome.NoPlacesLeft;
        }

        // A guard against the unique key rather than a substitute for it: two
        // lobbies can take the same place at once, and the index is what decides
        // which of them keeps it.
        var takenByCharacter = await context.TournamentRegistrations
            .AnyAsync(
                registration => registration.EventIdentifier == eventIdentifier
                    && registration.CharacterIdentifier == characterIdentifier,
                cancellationToken);
        if (takenByCharacter)
        {
            return TournamentReserveOutcome.AlreadyReserved;
        }

        var slot = TournamentRegistrationUtils.NextSlot(taken, capacity);
        context.TournamentRegistrations.Add(new TournamentRegistration
        {
            EventIdentifier = eventIdentifier,
            CharacterIdentifier = characterIdentifier,
            SlotIndex = slot,
            ReservedAt = now,
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Another lobby took the same place between the read and the write.
            return TournamentReserveOutcome.AlreadyReserved;
        }

        return TournamentReserveOutcome.Reserved;
    }
    /// <summary>Finds the place a character holds, when its event is still open.</summary>
    /// <param name="characterIdentifier">Character to look for.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<TournamentRegistration?> FindLiveAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifier <= 0)
        {
            return null;
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var live = await FindLiveRowsAsync(context, cancellationToken);
        return live.FirstOrDefault(row => row.CharacterIdentifier == characterIdentifier);
    }

    /// <summary>Releases the place a character holds.</summary>
    /// <param name="characterIdentifier">Character whose place is released.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What happened.</returns>
    public async Task<TournamentCancelOutcome> CancelAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifier <= 0)
        {
            return TournamentCancelOutcome.NotHeld;
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var live = await FindLiveRowsAsync(context, cancellationToken);
        var existing = live.FirstOrDefault(row => row.CharacterIdentifier == characterIdentifier);
        if (existing is null)
        {
            return TournamentCancelOutcome.NotHeld;
        }

        // A drawn field is playing: the seed order names this team, and the next
        // round is waiting for it. A place without a team was never drawn.
        if (existing.TeamIdentifier is not null
            && await context.TournamentBrackets
                .AnyAsync(
                    bracket => bracket.EventIdentifier == existing.EventIdentifier
                        && bracket.Status == TournamentBracketStatus.Running,
                    cancellationToken))
        {
            return TournamentCancelOutcome.AlreadyFrozen;
        }

        context.TournamentRegistrations.Remove(existing);
        await context.SaveChangesAsync(cancellationToken);
        return TournamentCancelOutcome.Released;
    }

    /// <summary>
    /// Releases the places of the teams an event drew, which is what a decided bracket owes
    /// its field: the entries have all been drawn, so holding them serves nothing
    /// and keeping them would let a finished event refuse the next one a seat.
    /// The frozen seeds and the result ledger are untouched, so the bracket can
    /// still be read back after its places are gone. A place taken while the bracket was
    /// played is kept: it belongs to the next field.
    /// </summary>
    /// <param name="eventIdentifier">Event whose field is finished.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Places released.</returns>
    public async Task<int> ReleaseEventAsync(
        int eventIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (eventIdentifier <= 0)
        {
            return 0;
        }

        await using var context = await CreateContextAsync(cancellationToken);
        var rows = await context.TournamentRegistrations
            .Where(registration => registration.EventIdentifier == eventIdentifier
                && context.TournamentSeeds.Any(seed => seed.EventIdentifier == eventIdentifier
                    && seed.TeamIdentifier == registration.TeamIdentifier))
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return 0;
        }

        context.TournamentRegistrations.RemoveRange(rows);
        await context.SaveChangesAsync(cancellationToken);
        return rows.Count;
    }

    /// <summary>
    /// Releases the places of a team that has played all of its matches, so that its
    /// players can enter again while the rest of the bracket is played.
    /// </summary>
    /// <param name="teamIdentifier">Team that has finished.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ReleaseTeamAsync(int teamIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.TournamentRegistrations
            .Where(registration => registration.TeamIdentifier == teamIdentifier)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Returns the places that are still live: those in an event the schedule
    /// still publishes. The advertised daily window has no say in it, because an
    /// entry is good until the event is decided or withdrawn: dropping it at
    /// midnight would leave its row in the way of the character's next entry.
    /// </summary>
    /// <param name="context">Context to read through.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task<List<TournamentRegistration>> FindLiveRowsAsync(
        Mgo2DatabaseContext context,
        CancellationToken cancellationToken)
    {
        var nowSeconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var open = await context.EventSchedules
            .Where(schedule => schedule.LobbySubtype == EventConstants.TournamentRegistrationSelector)
            .ToListAsync(cancellationToken);
        var openEvents = open
            .Where(schedule => EventScheduleService.IsPublished(schedule, nowSeconds))
            .Select(schedule => schedule.Identifier)
            .ToList();
        if (openEvents.Count == 0)
        {
            return [];
        }

        return await context.TournamentRegistrations
            .Where(registration => openEvents.Contains(registration.EventIdentifier))
            .OrderBy(registration => registration.Identifier)
            .ToListAsync(cancellationToken);
    }
}
