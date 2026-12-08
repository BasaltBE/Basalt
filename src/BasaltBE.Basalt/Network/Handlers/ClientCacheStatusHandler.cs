using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Network.ResourcePacks;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Network.Handlers;

internal sealed class ClientCacheStatusHandler {
    private readonly NetworkManager network;
    private readonly byte[] packInfo;

    public ClientCacheStatusHandler(NetworkManager network) {
        this.network = network;
        ResourcePack[] resourcePacks = network.ResourcePacks.Packs;
        PackInfoData[] packs = new PackInfoData[resourcePacks.Length];
        for (int i = 0; i < packs.Length; i++) {
            ResourcePack pack = resourcePacks[i];
            packs[i] = new PackInfoData {
                IdVersion = new PackIdVersion { PackId = pack.Id, Version = pack.Version },
                Size = (ulong)pack.ArchiveLength
            };
        }

        packInfo = network.PreparePacket(new ResourcePacksInfoPacket {
            ResourcePackRequired = network.ResourcePacks.Required,
            WorldTemplateIdVersion = new PackIdVersion { Version = "0.0.0" },
            ResourcePacks = packs
        });
    }

    public void Handle(NetworkPeer peer, Player? player, ClientCacheStatusPacket packet) {
        using ProfilerZone zone = Profiler.Zone("Network.ClientCacheStatus");
        if (player is null) throw new InvalidDataException("Client cache status arrived before player login.");

        network.SendPreparedPacket(player, packInfo);
        Logger.Scoped("Network").Debug(
            $"Sent resource pack info: {network.ResourcePacks.Packs.Length} packs (client cache: {packet.SupportsCache})."
        );
    }
}
