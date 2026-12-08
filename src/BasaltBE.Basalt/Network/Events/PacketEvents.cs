using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Network.Events;

public static class PacketEvents {
    public static readonly PacketEvent<CommandRequestPacket> CommandRequest = new(77);
    public static readonly PacketEvent<TextPacket> Text = new(9);
    public static readonly PacketEvent<ClientCacheStatusPacket> ClientCacheStatus = new();
    public static readonly PacketEvent<AnimatePacket> Animate = new(44);
    public static readonly PacketEvent<BlockPickRequestPacket> BlockPickRequest = new(34);
    public static readonly PacketEvent<ContainerClosePacket> ContainerClose = new();
    public static readonly PacketEvent<InteractPacket> Interact = new();
    public static readonly PacketEvent<InventoryTransactionPacket> InventoryTransaction = new(30);
    public static readonly PacketEvent<MobEquipmentPacket> MobEquipment = new(31);
    public static readonly PacketEvent<ItemStackRequestPacket> ItemStackRequest = new();
    public static readonly PacketEvent<LoginPacket> Login = new();
    public static readonly PacketEvent<PlayerAuthInputPacket> PlayerAuthInput = new();
    public static readonly PacketEvent<PlayStatusPacket> PlayStatus = new();
    public static readonly PacketEvent<RespawnPacket> Respawn = new(45);
    public static readonly PacketEvent<RequestChunkRadiusPacket> RequestChunkRadius = new();
    public static readonly PacketEvent<SetLocalPlayerAsInitializedPacket> SetLocalPlayerAsInitialized = new();
    public static readonly PacketEvent<RequestNetworkSettingsPacket> RequestNetworkSettings = new();
    public static readonly PacketEvent<ResourcePackChunkDataPacket> ResourcePackChunkData = new();
    public static readonly PacketEvent<ResourcePackChunkRequestPacket> ResourcePackChunkRequest = new();
    public static readonly PacketEvent<ResourcePackClientResponsePacket> ResourcePackClientResponse = new();
    public static readonly PacketEvent<ResourcePackDataInfoPacket> ResourcePackDataInfo = new();
    public static readonly PacketEvent<ResourcePacksInfoPacket> ResourcePacksInfo = new();
    public static readonly PacketEvent<ResourcePackStackPacket> ResourcePackStack = new();
    public static readonly PacketEvent<NetworkSettingsPacket> NetworkSettings = new();
    public static readonly PacketEvent<PacketViolationWarningPacket> PacketViolationWarning = new();
    public static readonly PacketEvent<ModalFormResponsePacket> ModalFormResponse = new(101);
    public static readonly PacketEvent<ServerboundDataStorePacket> ServerboundDataStore = new(332);
    public static readonly PacketEvent<ClientMovementPredictionSyncPacket> ClientMovementPredictionSync = new(322);
    public static readonly PacketEvent<ServerboundDiagnosticsPacket> ServerboundDiagnostics = new(315);
    public static readonly PacketEvent<ChatPacket> SignedChat = new(361);
    public static readonly PacketEvent<ServerboundRequestOnlineMusicPlaybackPacket> RequestOnlineMusicPlayback = new(362);
    public static readonly PacketEvent<PlayerToggleArmorVisibilityRequestPacket> ToggleArmorVisibility = new(364);
    public static readonly PacketEvent<VirtualContainerClosePacket> VirtualContainerClose = new(367);
}
