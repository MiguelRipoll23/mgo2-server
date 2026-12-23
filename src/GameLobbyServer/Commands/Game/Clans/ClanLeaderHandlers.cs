using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Clans;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Clans;

/// <summary>
/// Shared body of the commands only a clan's leader may send. All of them carry one
/// word, the character they are about, and are answered with one result word. The
/// clan is never on the wire: it is the one the caller leads.
/// </summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
/// <param name="replyCommand">Command that carries the result.</param>
public abstract class ClanLeaderHandlerBase(
    ClanService clanService,
    SessionHelper sessionHelper,
    ushort replyCommand) : ICommandHandler
{
    /// <summary>Service that owns the clans.</summary>
    protected ClanService ClanService { get; } = clanService;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var membership = session.CharacterIdentifier is { } characterIdentifier
            ? await ClanService.FindMembershipByCharacterAsync(characterIdentifier, cancellationToken)
            : null;

        uint result;
        if (membership is not { IsLeader: true })
        {
            result = ErrorCodeConstants.ResultNotClanLeader;
        }
        else if (packet.Payload.Length < sizeof(uint))
        {
            result = ErrorCodeConstants.ResultGeneral;
        }
        else
        {
            var targetIdentifier = (int)new PacketReader(packet.Payload).ReadUInt32();
            result = await ApplyAsync(membership, targetIdentifier, cancellationToken)
                ? ErrorCodeConstants.ResultNone
                : ErrorCodeConstants.ResultGeneral;
        }

        await sessionHelper.SendResultAsync(session, replyCommand, result, cancellationToken);
    }

    /// <summary>Carries the command out on the clan the caller leads.</summary>
    /// <param name="leader">Membership of the caller.</param>
    /// <param name="targetIdentifier">Character the command names.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns><c>false</c> when the character is not one the command can be about.</returns>
    protected abstract Task<bool> ApplyAsync(ClanMembership leader, int targetIdentifier, CancellationToken cancellationToken);
}

/// <summary>Accepts a pending clan application.</summary>
/// <param name="clanService">Service that owns the clans and their applications.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class AcceptClanJoinHandler(ClanService clanService, SessionHelper sessionHelper)
    : ClanLeaderHandlerBase(clanService, sessionHelper, CommandConstants.AcceptClanJoinResult)
{
    /// <inheritdoc />
    protected override Task<bool> ApplyAsync(ClanMembership leader, int targetIdentifier, CancellationToken cancellationToken) =>
        ClanService.ApproveAsync(leader.ClanIdentifier, targetIdentifier, cancellationToken);
}

/// <summary>Declines a pending clan application.</summary>
/// <param name="clanService">Service that owns the clans and their applications.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class DeclineClanJoinHandler(ClanService clanService, SessionHelper sessionHelper)
    : ClanLeaderHandlerBase(clanService, sessionHelper, CommandConstants.DeclineClanJoinResult)
{
    /// <inheritdoc />
    protected override Task<bool> ApplyAsync(ClanMembership leader, int targetIdentifier, CancellationToken cancellationToken) =>
        ClanService.DeclineAsync(leader.ClanIdentifier, targetIdentifier, cancellationToken);
}

/// <summary>Removes a member from the clan. The leader cannot banish themselves.</summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class BanishClanMemberHandler(ClanService clanService, SessionHelper sessionHelper)
    : ClanLeaderHandlerBase(clanService, sessionHelper, CommandConstants.BanishClanMemberResult)
{
    /// <inheritdoc />
    protected override async Task<bool> ApplyAsync(ClanMembership leader, int targetIdentifier, CancellationToken cancellationToken)
    {
        var member = await ClanService.GetMemberAsync(leader.ClanIdentifier, targetIdentifier, cancellationToken);
        if (member is null || member.Identifier == leader.MemberIdentifier)
        {
            return false;
        }

        await ClanService.RemoveMemberAsync(leader.ClanIdentifier, targetIdentifier, cancellationToken);
        return true;
    }
}

/// <summary>Hands the clan over to another of its members.</summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class TransferClanLeadershipHandler(ClanService clanService, SessionHelper sessionHelper)
    : ClanLeaderHandlerBase(clanService, sessionHelper, CommandConstants.TransferClanLeadershipResult)
{
    /// <inheritdoc />
    protected override async Task<bool> ApplyAsync(ClanMembership leader, int targetIdentifier, CancellationToken cancellationToken)
    {
        var member = await ClanService.GetMemberAsync(leader.ClanIdentifier, targetIdentifier, cancellationToken);
        if (member is null)
        {
            return false;
        }

        await ClanService.SetLeaderAsync(leader.ClanIdentifier, member.Identifier, cancellationToken);
        return true;
    }
}

/// <summary>Gives a member the right to edit the emblem, or takes it back with a zero.</summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class SetEmblemEditorHandler(ClanService clanService, SessionHelper sessionHelper)
    : ClanLeaderHandlerBase(clanService, sessionHelper, CommandConstants.SetEmblemEditorResult)
{
    /// <inheritdoc />
    protected override async Task<bool> ApplyAsync(ClanMembership leader, int targetIdentifier, CancellationToken cancellationToken)
    {
        if (targetIdentifier == 0)
        {
            await ClanService.SetEmblemEditorAsync(leader.ClanIdentifier, null, cancellationToken);
            return true;
        }

        var member = await ClanService.GetMemberAsync(leader.ClanIdentifier, targetIdentifier, cancellationToken);
        if (member is null)
        {
            return false;
        }

        await ClanService.SetEmblemEditorAsync(leader.ClanIdentifier, member.Identifier, cancellationToken);
        return true;
    }
}
