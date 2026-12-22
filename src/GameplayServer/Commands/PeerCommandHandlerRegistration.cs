using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Udp;
using Mgo2Server.GameplayServer.Commands.Peer.Connection;
using Mgo2Server.GameplayServer.Commands.Peer.Gameplay;
using Mgo2Server.GameplayServer.Commands.Peer.Room;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.GameplayServer.Commands;

/// <summary>
/// Registers every peer command handler this server dispatches.
/// </summary>
public static class PeerCommandHandlerRegistration
{
    /// <summary>Registers the handlers of this server.</summary>
    /// <param name="registry">Registry to register with.</param>
    public static void RegisterCommandHandlers(PeerCommandRegistry registry)
    {
        registry.Register<AcceptHandshakeHandler>(UdpCommandConstants.Handshake);
        registry.Register<PeerKeepAliveHandler>(UdpCommandConstants.KeepAlive);
        registry.Register<RoomRecordHandler>(UdpCommandConstants.RoomRecord);
        // The tag a live joiner opens with. It carries the same player record
        // as the roster type, so it is answered the same way; registering only
        // the roster type is what left a join with no handler and no roster.
        registry.Register<RoomRecordHandler>(UdpCommandConstants.JoinRequest);
        // Join-probe records the client sends on reconnection attempts after a
        // stalled join. Recognised so they are not dropped as unknown commands;
        // not answered because the server cannot read what they mean.
        registry.Register<JoinProbeHandler>(UdpCommandConstants.JoinProbe);

        // A client's synced-table request travels on the round's own payload record,
        // which alternates between two values as rounds succeed each other
        // (0x1ade, then 0x12de a 0x800 bit along). Both are registered so the
        // report reaches MatchStartRunService rather than being dropped as an
        // unknown command; the handler reads the body, because the same identifier
        // carries the round's other payloads, which belong on the relay and not
        // to a round.
        foreach (var identifier in MatchRecordGenerationUtils.SyncedTableRequestIdentifiers)
        {
            registry.Register<SyncedTableRequestHandler>(identifier);
        }

        // The join state record, sent in the same datagram as the report and
        // carrying the player's own lobby slot. Below the tick threshold, so
        // without a handler it would be relayed as an unnamed gameplay record;
        // registering it makes the relay a decision rather than a default, and
        // its answer rides the run.
        foreach (var identifier in MatchRecordGenerationUtils.JoinStateIdentifiers)
        {
            registry.Register<JoinStateHandler>(identifier);
        }

        // The weapon-select block a client reports its own choices on: six
        // identifiers, each a two-byte body of the value and the reporting
        // player's slot (WeaponSelectionBodiesUtils). Three of them carry the
        // three weapon families, and those are the three a client reports on. The
        // records are otherwise only answered by the answer pass; registering them
        // is what lets the choice be filed and the slot's block be published.
        // 0x12e1 is not of this block: it is the dog tags' stream (DogTagHandler). Both rounds' sets and both class-bit forms are
        // registered: a Survival client reports on 0x1ae2 through its briefing and
        // as 0x92e4 in its round, and bound to the round's plain set alone those
        // reports were only acknowledged and never answered with their rows.
        foreach (var identifier in WeaponSelectionBodiesUtils.ReportIdentifiers)
        {
            registry.Register<WeaponSelectionHandler>(identifier);
        }

        // Chat macros share 0x1a58 with the room count. The four-byte macro body
        // was relayed without a handler, so the sender never received the host's
        // kind-2 confirmation and its macro did not appear. Registering both
        // generations and both class-bit forms makes that confirmation a
        // decision: the capture's first macro is `0x1a58` and every later one is
        // `0x9a58`. A two-byte room count under the same identifiers stays on the
        // relay.
        foreach (var identifier in MatchRecordGenerationUtils.ChatMacroIdentifiers)
        {
            registry.Register<ChatMacroHandler>(identifier);
        }

        // The players' vitals, the two identifiers that carry one player's health
        // and stamina each. They are tick records the relay would otherwise pass
        // on unread, and reading them is what gives the host a value to know: the
        // handler keeps the last one and still relays the record.
        registry.Register<PlayerVitalsHandler>(PlayerVitalsRecordUtility.FirstPlayerType);
        registry.Register<PlayerVitalsHandler>(PlayerVitalsRecordUtility.SecondPlayerType);

        // The operations stream, which carries the round's clock and state block
        // and, under opcode 0x09 the kill feed and under 0x1f a client's briefing
        // ready state. Both rounds' sets are registered and both class-bit forms,
        // because a round plays under the set its own report arrived on. The
        // handler reads the body: the identifier cannot tell a ready from the
        // clock beside it.
        foreach (var identifier in MatchRecordGenerationUtils.OperationsIdentifiers)
        {
            registry.Register<OperationsStreamHandler>(identifier);
        }

        // A carried target's object: a peer's request to take it, or its release,
        // which the round's rule answers (Rules.RuleEngineService).
        foreach (var identifier in Rules.RuleRecordBodiesUtils.TargetIdentifiers)
        {
            registry.Register<TargetObjectHandler>(identifier);
        }

        // A Base gauge's object: a peer's step request while its player stands in
        // the base, which the round's rule applies (Rules.BaseCaptureService).
        foreach (var identifier in Rules.RuleRecordBodiesUtils.BaseGaugeIdentifiers)
        {
            registry.Register<BaseGaugeHandler>(identifier);
        }

        // The world-object stream, where a peer asks for an item box or a dropped
        // item: the host's answer is what lets it pick the item up.
        foreach (var identifier in WorldObjectPickupHandler.Identifiers)
        {
            registry.Register<WorldObjectPickupHandler>(identifier);
        }

        // The placed-devices object, where a peer's record of Bomb's defuse travels;
        // every record on it is still relayed as before.
        foreach (var identifier in BombDeviceHandler.Identifiers)
        {
            registry.Register<BombDeviceHandler>(identifier);
        }

        // The turrets, mortars and catapults, whose user the host decides.
        foreach (var identifier in StageObjects.StageObjectIdentifiersUtils.Identifiers)
        {
            registry.Register<StageObjectHandler>(identifier);
        }

        // The dog tags, whose state and holders are the host's.
        foreach (var identifier in StageObjects.StageObjectIdentifiersUtils.DogTagIdentifiers)
        {
            registry.Register<DogTagHandler>(identifier);
        }

        // The partial values of the synced table: a decoy box dented, not yet gone.
        foreach (var identifier in Rooms.SyncedValueService.PartialIdentifiers)
        {
            registry.Register<SyncedValueHandler>(identifier);
        }
    }

    /// <summary>
    /// Registers every peer command handler with the container.
    /// </summary>
    /// <remarks>
    /// The two lists belong together. The dispatcher resolves a handler from the
    /// container by the type the registry named, so a handler registered above and
    /// missing here is not a type with no behaviour but a message that throws on
    /// arrival and takes the rest of its frame's messages with it.
    /// </remarks>
    /// <param name="services">Container to register with.</param>
    public static IServiceCollection AddCommandHandlers(this IServiceCollection services)
    {
        services.AddSingleton<AcceptHandshakeHandler>();
        services.AddSingleton<PeerKeepAliveHandler>();
        services.AddSingleton<RosterAnswerService>();
        services.AddSingleton<RoomMemberAnnouncementService>();
        services.AddSingleton<RoomRecordHandler>();
        services.AddSingleton<JoinProbeHandler>();
        services.AddSingleton<SyncedTableRequestHandler>();
        services.AddSingleton<JoinStateHandler>();
        services.AddSingleton<WeaponSelectionHandler>();
        services.AddSingleton<ChatMacroAudienceService>();
        services.AddSingleton<ChatMacroHandler>();
        services.AddSingleton<PlayerVitalsHandler>();
        services.AddSingleton<WorldObjectPickupHandler>();
        services.AddSingleton<OperationsStreamHandler>();
        services.AddSingleton<TargetObjectHandler>();
        services.AddSingleton<BombDeviceHandler>();
        services.AddSingleton<BaseGaugeHandler>();
        services.AddSingleton<StageObjectHandler>();
        services.AddSingleton<DogTagHandler>();
        services.AddSingleton<SyncedValueHandler>();
        return services;
    }
}
