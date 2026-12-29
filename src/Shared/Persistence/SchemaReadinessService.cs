using Mgo2Server.Shared.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Persistence;

/// <summary>
/// Holds a server's startup until the database has every migration the server was
/// built with.
/// <para>
/// The migrations and the servers are published and rolled out independently, so a
/// new server can start before the schema it needs is in place. This only reads
/// which migrations were applied: the migration bundle is what applies them. A
/// database that is ahead of the server, which is what a rollback leaves behind, is
/// ready.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory of the database contexts.</param>
/// <param name="logger">Logger of the service.</param>
public sealed class SchemaReadinessService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ILogger<SchemaReadinessService> logger)
{
    /// <summary>Wait between two looks at the applied migrations.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Returns once no migration this server was built with is pending. The wait has
    /// no limit of its own: the platform's startup probe is what bounds it.
    /// </summary>
    /// <param name="cancellationToken">Token that stops the startup.</param>
    public async Task WaitUntilReadyAsync(CancellationToken cancellationToken = default)
    {
        var reportedCount = 0;

        while (true)
        {
            var pending = await StartupUtils.RetryAsync(
                "read the applied migrations",
                ReadPendingMigrationsAsync,
                logger,
                cancellationToken);

            if (pending.Count == 0)
            {
                if (reportedCount > 0)
                {
                    logger.LogWarning("The database schema is up to date; the startup continues");
                }

                return;
            }

            if (pending.Count != reportedCount)
            {
                reportedCount = pending.Count;
                logger.LogWarning(
                    "Waiting for {PendingCount} migrations to be applied, up to {LastMigration}",
                    pending.Count,
                    pending[^1]);
            }

            await Task.Delay(PollInterval, cancellationToken);
        }
    }

    private async Task<IReadOnlyList<string>> ReadPendingMigrationsAsync(CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return [.. await context.Database.GetPendingMigrationsAsync(cancellationToken)];
    }
}
