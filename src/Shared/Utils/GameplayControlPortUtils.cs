using Mgo2Server.Shared.Constants;

namespace Mgo2Server.Shared.Utils;

/// <summary>
/// Names the TCP port of a dedicated host's control channel from the UDP port it
/// plays on, so the host that listens and the callers that dial it agree without
/// a second registered value.
/// </summary>
public static class GameplayControlPortUtils
{
    /// <summary>Highest port number a socket can use.</summary>
    private const int HighestPort = 65535;

    /// <summary>Control port of the host that plays on a UDP port.</summary>
    /// <param name="gameplayPort">UDP port the host plays on.</param>
    /// <returns>The TCP port its control channel listens on.</returns>
    public static int For(int gameplayPort) =>
        gameplayPort + PortConstants.GameplayControlPortOffset <= HighestPort
            ? gameplayPort + PortConstants.GameplayControlPortOffset
            : gameplayPort - PortConstants.GameplayControlPortOffset;
}
