using System.Diagnostics;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Network.ResourcePacks;
using BasaltBE.Basalt.Warmup;
using BasaltBE.Logging;
using BasaltBE.Network.Types;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Network.Handlers;

[Warmup]
internal sealed class ResourcePackClientResponseHandler {
    private static readonly Experiments PreviewExperiments = new() {
        Toggles = [new ExperimentToggle { Name = "offhand_parity", Enabled = true }],
        ExperimentsEverToggled = true
    };

    private readonly NetworkManager network;
    private readonly byte[] stackWithPacks;
    private readonly byte[] emptyStack;
    private readonly byte[] emptyStructures;

    public ResourcePackClientResponseHandler(NetworkManager network) {
        this.network = network;
        ResourcePack[] packs = network.ResourcePacks.Packs;
        stackWithPacks = network.PreparePacket(new ResourcePackStackPacket {
            TexturePackRequired = network.ResourcePacks.Required,
            TexturePacks = Array.ConvertAll(packs, static pack => new PackInstanceId {
                PackId = pack.Id.ToString(),
                Version = pack.Version
            }),
            BaseGameVersion = BedrockProtocol.MinecraftVersion,
            Experiments = PreviewExperiments
        });
        emptyStack = packs.Length == 0 ? stackWithPacks : network.PreparePacket(new ResourcePackStackPacket {
            TexturePackRequired = network.ResourcePacks.Required,
            BaseGameVersion = BedrockProtocol.MinecraftVersion,
            Experiments = PreviewExperiments
        });
        emptyStructures = network.PreparePackets(EmptyStructurePackets);
    }

    static readonly DataPacket[] EmptyStructurePackets = [
        new JigsawStructureDataPacket {
            StructureData = new CompoundTag()
                .Add("processors", new ListTag())
                .Add("template_pools", new ListTag())
                .Add("jigsaws", new ListTag())
                .Add("structure_sets", new ListTag())
        },
        new VoxelShapesPacket()
    ];

    public void Handle(NetworkPeer peer, Player? player, ResourcePackClientResponsePacket packet) {
        using ProfilerZone zone = Profiler.Zone("Network.ResourcePackResponse");
        if (player is null) throw new InvalidDataException("Resource pack response arrived before player login.");

        switch (packet.Response) {
            case ResourcePackClientResponseDownloading downloading:
                SendPackData(player, downloading);
                break;
            case ResourcePackClientResponseDownloadingFinished:
                network.SendPreparedPacket(player, stackWithPacks);
                break;
            case ResourcePackClientResponseStackFinished:
                long started = Stopwatch.GetTimestamp();
                Logger.Scoped("Network").Debug("Resource packs applied by client.");
                if (network.Server.CustomDimensions.Count > 0) {
                    network.SendPreparedPackets(player, [
                        emptyStructures,
                        network.SerializedPackets.Get<DimensionDataPacket>(),
                        network.SerializedPackets.Get<BiomeDefinitionListPacket>()
                    ]);
                } else {
                    network.SendPreparedPacket(player, emptyStructures);
                }
                long beforeStartGame = Stopwatch.GetTimestamp();
                player.SendPacket(new StartGamePacket {
                    EntityId = player.UniqueId,
                    RuntimeId = player.RuntimeId,
                    GameType = player.GameType,
                    LevelCurrentTime = player.Dimension.World is { } world
                        ? (ulong)((world.GameTime % 24000 + 24000) % 24000)
                        : player.Dimension.TickValue % 24000,
                    Position = player.GetHeadPosition(),
                    Settings = new LevelSettings {
                        Experiments = PreviewExperiments,
                        Rules = player.Dimension.World?.GameRules.CreatePacketData() ?? new GameRulesChangedPacketData(),
                        RainLevel = player.Dimension.Raining ? 1 : 0,
                        LightningLevel = player.Dimension.Thundering ? 1 : 0,
                        SpawnSettings = new SpawnSettings {
                            SpawnBiomeType = SpawnBiomeType.Default,
                            Dimension = player.Dimension.RuntimeId
                        },
                        GeneratorType = player.Dimension.GeneratorType,
                        GameType = player.GameType,
                        GameDifficulty = player.Dimension.Difficulty,
                        DefaultSpawnBlockPosition = new BlockPos {
                            X = (int)MathF.Floor(player.Dimension.SpawnPosition.X),
                            Y = (int)MathF.Floor(player.Dimension.SpawnPosition.Y),
                            Z = (int)MathF.Floor(player.Dimension.SpawnPosition.Z)
                        },
                        MultiplayerGameIntent = true,
                        CommandsEnabled = true,
                        LanBroadcastIntent = true,
                        XboxLiveBroadcastSetting = GamePublishSetting.Public,
                        PlatformBroadcastSetting = GamePublishSetting.Public,
                        TexturePacksRequired = network.ResourcePacks.Required,
                        PlayerPermissions = PlayerPermissionLevel.Member,
                        BaseGameVersion = network.Advertisement.Version
                    },
                    LevelName = network.Advertisement.Level,
                    MovementSettings = new SyncedPlayerMovementSettings {
                        RewindHistorySize = 40,
                        ServerAuthoritativeBlockBreaking = true
                    },
                    MultiplayerCorrelationId = Guid.NewGuid().ToString(),
                    EnableItemStackNetManager = true,
                    ServerVersion = network.Advertisement.Version,
                    ServerTelemetryData = new ServerTelemetryData {
                        OwnerId = network.Advertisement.Name
                    },
                    BlockNetworkIdsAreHashes = true,
                    BlockProperties = BlockPalette.Properties
                });
                long afterStartGame = Stopwatch.GetTimestamp();
                network.SendPreparedPackets(player, [
                    network.SerializedPackets.Get<ItemRegistryPacket>(),
                    network.SerializedPackets.Get<AvailableActorIdentifiersPacket>()
                ]);
                Volatile.Write(ref player.Permissions.Dirty, false);
                player.SendPacket([
                    player.Attributes.CreateUpdate(player.RuntimeId, all: true)!,
                    player.Flags.CreateUpdate(player.RuntimeId),
                    player.Abilities.CreateUpdate(player.UniqueId, player.Permissions),
                    new PlayStatusPacket {
                        Status = PlayStatus.PlayerSpawn
                    },
                    new SetCommandsEnabledPacket { Enabled = true }
                ]);
                var commands = network.Server.Commands.GetCatalog(player.Permissions);
                network.SendPreparedPackets(player, [
                    commands.Payload,
                    network.SerializedPackets.Get<CreativeContentPacket>(),
                    network.SerializedPackets.Get<CraftingDataPacket>()
                ]);
                long finished = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(started, finished).TotalMilliseconds >= 20) {
                    double setup = Stopwatch.GetElapsedTime(started, beforeStartGame).TotalMilliseconds;
                    double startGame = Stopwatch.GetElapsedTime(beforeStartGame, afterStartGame).TotalMilliseconds;
                    double remaining = Stopwatch.GetElapsedTime(afterStartGame, finished).TotalMilliseconds;
                    Logger.Scoped("Network").Warn(FormattableString.Invariant(
                        $"Slow resource-pack completion (setup: {setup:F3} ms, StartGame: {startGame:F3} ms, registries and player state: {remaining:F3} ms)."
                    ));
                }
                break;
            case ResourcePackClientResponseCancel:
                if (network.ResourcePacks.Required) {
                    const string message = "This server requires its resource packs.";
                    player.SendPacket(new DisconnectPacket {
                        Reason = DisconnectFailReason.Unknown,
                        Message = message,
                        FilteredMessage = message
                    });
                    break;
                }

                player.RequestedResourcePacks.Clear();
                network.SendPreparedPacket(player, emptyStack);
                break;
            default:
                throw new InvalidDataException("Unknown resource pack response.");
        }
    }

    private void SendPackData(Player player, ResourcePackClientResponseDownloading downloading) {
        foreach (string resourceName in downloading.PackIds) {
            if (!network.ResourcePacks.TryGet(resourceName, out ResourcePack? pack) || pack is null)
                throw new InvalidDataException($"Client requested unknown resource pack '{resourceName}'.");

            player.RequestedResourcePacks.Add(pack.Id);
            player.SendPacket(new ResourcePackDataInfoPacket {
                ResourceName = pack.ResourceName,
                ChunkSize = ResourcePackManager.ChunkSize,
                NumberOfChunks = pack.GetChunkCount(ResourcePackManager.ChunkSize),
                FileSize = (ulong)pack.ArchiveLength,
                FileHash = pack.Hash,
                PackType = 6
            });
        }
    }
}
