using Mgo2Server.Shared.Domain.Events;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.Infrastructure.DependencyInjection;

/// <summary>Registers the services that enter, draw and play a Tournament.</summary>
public static class TournamentServiceCollectionExtensions
{
    /// <summary>Adds the Tournament services.</summary>
    /// <param name="services">Collection to add them to.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddTournamentServices(this IServiceCollection services)
    {
        services.AddSingleton<TournamentRegistrationService>();
        services.AddSingleton<TournamentSubmissionService>();
        services.AddSingleton<TournamentTeamEntryService>();
        services.AddSingleton<TournamentTeamDisbandService>();
        services.AddSingleton<TournamentTeamFinishService>();
        services.AddSingleton<TournamentWithdrawalService>();
        services.AddSingleton<TournamentTeamReturnService>();
        services.AddSingleton<TournamentArrivalService>();
        services.AddSingleton<TournamentSoloPlayerService>();
        services.AddSingleton<TournamentLoneTeamService>();
        services.AddSingleton<TournamentRosterService>();
        services.AddSingleton<TournamentFormationService>();
        services.AddSingleton<TournamentLoneEntryService>();
        services.AddSingleton<TournamentBracketService>();
        services.AddSingleton<TournamentMatchService>();
        services.AddSingleton<TournamentDrawService>();
        services.AddSingleton<TournamentUnplayedFixtureService>();

        return services;
    }
}
