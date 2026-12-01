using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Protocol;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Handlers;

[Warmup]
internal sealed class RequestNetworkSettingsHandler(NetworkManager network) {
    internal static NetworkSettingsPacket CreateSettings(PacketCompressionAlgorithm algorithm) => new() {
        CompressionThreshold = algorithm == PacketCompressionAlgorithm.None ? (ushort)0 : NetworkManager.CompressionThreshold,
        CompressionAlgorithm = algorithm
    };

    public void Handle(NetworkPeer peer, Player? player, RequestNetworkSettingsPacket packet) {
        using ProfilerZone zone = Profiler.Zone("Network.RequestNetworkSettings");
        if (player is not null || network.CompressionNegotiated(peer))
            throw new InvalidDataException("RequestNetworkSettingsHandler: Player already exists.");

        if (packet.ClientNetworkVersion < BedrockProtocol.MinimumProtocolVersion ||
            packet.ClientNetworkVersion > BedrockProtocol.ProtocolVersion) {
            bool outdatedClient = packet.ClientNetworkVersion < BedrockProtocol.MinimumProtocolVersion;
            string message = outdatedClient
                ? $"Outdated client. Please use Minecraft {BedrockProtocol.MinecraftVersion}."
                : $"Outdated server. Please use Minecraft {BedrockProtocol.MinecraftVersion}.";

            network.SendPacket(peer, new DisconnectPacket {
                Reason = outdatedClient ? DisconnectFailReason.OutdatedClient : DisconnectFailReason.OutdatedServer,
                Message = message,
                FilteredMessage = message
            }, compress: false);
            Logger.Scoped("Network").Warn($"Rejected unsupported Bedrock protocol {packet.ClientNetworkVersion}.");
            return;
        }

        network.SendNetworkSettings(peer);
        network.SetCompression(peer);
        Logger.Scoped("Network").Debug($"Bedrock protocol {packet.ClientNetworkVersion} negotiated.");
    }
}
