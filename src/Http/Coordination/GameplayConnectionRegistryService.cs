using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Http.Coordination;

/// <summary>
/// The dedicated gameplay servers whose stream is currently open, by the
/// character they play as. A command for a server is handed to this service
/// instead of dialing it: every connection is made to the API, never from it.
/// </summary>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayConnectionRegistryService(ILogger<GameplayConnectionRegistryService> logger)
{
    private readonly ConcurrentDictionary<string, GameplayConnection> connections = [];

    /// <summary>Records a stream as the one of its server, replacing one it abandoned.</summary>
    /// <param name="characterName">Character the server registered with.</param>
    /// <returns>The connection the stream owns; it must be handed back on close.</returns>
    public GameplayConnection Open(string characterName)
    {
        var connection = new GameplayConnection(characterName);
        if (connections.TryGetValue(characterName, out var previous))
        {
            logger.LogInformation("Gameplay server {CharacterName} reconnected; replacing its stream", characterName);
            previous.Close();
        }

        connections[characterName] = connection;
        return connection;
    }

    /// <summary>Forgets a stream, but only while it is still the one the registry holds.</summary>
    /// <param name="connection">Connection the stream owns.</param>
    /// <returns>Whether it was the current stream of its server.</returns>
    public bool Close(GameplayConnection connection)
    {
        connection.Close();
        return connections.TryRemove(
            new KeyValuePair<string, GameplayConnection>(connection.CharacterName, connection));
    }

    /// <summary>The streams that are open now.</summary>
    public IReadOnlyCollection<GameplayConnection> All => [.. connections.Values];

    /// <summary>Finds the open stream of a server.</summary>
    /// <param name="characterName">Character the server plays as.</param>
    /// <returns>The connection, or <c>null</c> when the server is not connected.</returns>
    public GameplayConnection? Find(string characterName) =>
        connections.TryGetValue(characterName, out var connection) ? connection : null;
}
