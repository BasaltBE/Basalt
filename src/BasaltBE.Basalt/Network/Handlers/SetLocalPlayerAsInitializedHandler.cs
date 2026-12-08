using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

internal sealed class SetLocalPlayerAsInitializedHandler {
    public void Handle(NetworkPeer peer, Player? player, SetLocalPlayerAsInitializedPacket packet) {
        using ProfilerZone zone = Profiler.Zone("Network.SetLocalPlayerAsInitialized");
        if (player is null) throw new InvalidDataException("Player initialization arrived before player login.");
        if (packet.RuntimeId != player.RuntimeId)
            throw new InvalidDataException("Player initialization runtime ID does not match the logged in player.");

        using Lock.Scope tickSync = player.TickSync.EnterScope();
        if (player.Spawned || player.Disposed) return;
        player.Spawned = true;
        player.OnSpawn();
        var events = player.Network.Server.Events;
        if (events.HasSubscribers<PlayerSpawnEvent>()) events.Emit(new PlayerSpawnEvent(player));

        Logger.Scoped("Network").Info($"Player {player.Username} Spawned in.");
    }
}
