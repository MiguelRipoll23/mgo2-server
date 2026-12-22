using System.Diagnostics;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Utils;

/// <summary>
/// Keeps a coordination stream to the HTTP API alive: notices a connection that died
/// without a word, and opens the next one after an exponentially growing wait.
/// </summary>
/// <remarks>
/// A stream may carry nothing for days. A network path that drops it silently is only
/// noticed by the side that writes, and the servers mostly read, so without the pings
/// of <see cref="CreateHandler"/> a server waits forever on a stream the API already
/// closed, and is reported as not connected until it restarts.
/// </remarks>
public static class CoordinationReconnectUtils
{
    /// <summary>Silence after which the connection is pinged.</summary>
    public static readonly TimeSpan KeepAliveDelay = TimeSpan.FromSeconds(30);

    /// <summary>How long a ping may go unanswered before the connection is given up.</summary>
    public static readonly TimeSpan KeepAliveTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Wait after the first loss; each further one doubles it.</summary>
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long a stream has to live to count as a recovery. An endpoint that accepts a
    /// stream and ends it at once keeps backing off.
    /// </summary>
    private static readonly TimeSpan StableAfter = TimeSpan.FromSeconds(30);

    /// <summary>Fraction of a wait added at random, so servers do not return in step.</summary>
    private const double JitterFraction = 0.2;

    /// <summary>Builds the handler of a coordination channel, which pings a silent connection.</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        ConnectTimeout = KeepAliveTimeout,
        EnableMultipleHttp2Connections = true,
        KeepAlivePingDelay = KeepAliveDelay,
        KeepAlivePingTimeout = KeepAliveTimeout,
        KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
    };

    /// <summary>Keeps one connection open until the token is cancelled.</summary>
    /// <param name="options">Options that hold the endpoint and the longest wait.</param>
    /// <param name="logger">Logger of the service that owns the connection.</param>
    /// <param name="connect">Opens one connection and completes or throws once it has ended.</param>
    /// <param name="cancellationToken">Token that stops the loop.</param>
    public static async Task RunAsync(
        CoordinationOptions options,
        ILogger logger,
        Func<CancellationToken, Task> connect,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(connect);

        var losses = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            var opened = Stopwatch.GetTimestamp();
            Exception? failure = null;
            try
            {
                await connect(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            losses = Stopwatch.GetElapsedTime(opened) >= StableAfter ? 1 : losses + 1;
            var delay = DelayAfter(losses, options.ReconnectCeiling);
            logger.LogWarning(
                failure,
                "The coordination stream to {Url} is down; attempt {Attempt} follows in {Delay:0.0}s",
                options.ServerUrl,
                losses,
                delay.TotalSeconds);

            try
            {
                await Task.Delay(delay, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>The wait after a number of losses in a row, doubled each time up to the ceiling.</summary>
    /// <param name="losses">Losses in a row, one or more.</param>
    /// <param name="ceiling">Longest wait before the random share is added.</param>
    private static TimeSpan DelayAfter(int losses, TimeSpan ceiling)
    {
        var delay = InitialDelay;
        for (var doubling = 1; doubling < losses && delay < ceiling; doubling++)
        {
            delay += delay;
        }

        // A ceiling under the first wait would turn the loop into a busy one.
        var longest = ceiling > InitialDelay ? ceiling : InitialDelay;
        delay = delay > longest ? longest : delay;
        return delay + (delay * (Random.Shared.NextDouble() * JitterFraction));
    }
}
