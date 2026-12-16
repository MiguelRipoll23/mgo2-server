using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Reads what a peer writes on a Base gauge's object: the step its client asks for
/// while its player stands in the base, which the round's rule applies.
/// </summary>
/// <remarks>
/// A step is the host's to apply and is not relayed: the other clients read only the
/// host's <c>03 &lt;progress&gt;</c> (<c>RepressBase_Tick</c>, ELF <c>0x741710</c>).
/// Any other record on the object is relayed as every unhandled record is.
/// </remarks>
/// <param name="rules">The round's rule.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class BaseGaugeHandler(RuleEngineService rules, ILogger<BaseGaugeHandler> logger) : IPeerCommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        if (RuleRecordBodiesUtils.BaseIndexOf(context.Message.Type) is { } index
            && await rules.NoteBaseStepAsync(index, body))
        {
            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.LogTrace(
                    "UDP {LocalPort}: step {Body} on base {Index}",
                    context.LocalPort,
                    Convert.ToHexString(body),
                    index + 1);
            }

            return;
        }

        var relay = context.Relay ?? context.Broadcast;
        await relay(context.Message.Type, body, context.Message.Flags);
    }
}
