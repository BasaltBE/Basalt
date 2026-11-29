using BasaltBE.Basalt.Commands;
using BasaltBE.Basalt.Commands.Enums;
using BasaltBE.Basalt.Commands.Types;
using BasaltBE.Basalt.Commands.Vanilla;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Entities.Types.Components;
using BasaltBE.Basalt.Worlds;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Types;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Basalt.Worlds.Providers;
using BasaltBE.Basalt.Worlds.Providers.Types;
using BasaltBE.Basalt.Worlds.Types;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using Xunit;
using System.Diagnostics;
using System.Threading;

namespace BasaltBE.Basalt.Tests;

public sealed class ChickenJockeyTests {
    static ChickenJockeyTests() => EntityPalette.RegisterTrait<RideableTrait>();

    [Fact]
    public void RideableTraitAcceptsConfiguredRiderFamilies() {
        using MultiplayerFixture fixture = new();
        Entity vehicle = new(new EntityType {
            Identifier = "test:rideable",
            Components = ["minecraft:rideable"],
            PropertiesPayload = new EntityTypePayload {
                Components = new EntityComponentPayloads {
                    Rideable = new EntityRideableComponent {
                        FamilyTypes = ["pig"],
                        SeatCount = 1,
                        Seats = [new EntityRideableSeat { Position = [0, 0.5, 0] }]
                    }
                }
            }
        });
        vehicle.Spawn(fixture.Dimension);
        Entity rider = new("minecraft:pig");
        rider.Spawn(fixture.Dimension);

        Assert.True(vehicle.GetTrait<RideableTrait>()!.AttachRider(rider));
        Assert.True(rider.Flags.Get(ActorFlag.Riding));
        Assert.Same(vehicle, rider.GetTrait<EntityRidingTrait>()!.Vehicle);
        Assert.Equal(vehicle.Position.Y + 0.5f + rider.GetCollisionHeight() * 0.5f, rider.Position.Y);
    }

    [Fact]
    public void SummonAliasCreatesBabyZombieRidingChicken() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        SummonCommand command = new();
        CommandContext context = new(fixture.Server, player) {
            Parameters = command.Overloads[0].Parameters,
            Arguments = ["chicken_jockey", new Vec3 { X = 2.5f, Y = 1, Z = 3.5f }]
        };

        CommandResult result = command.Execute(context);

        Assert.True(result.Success);
        Assert.Contains("chicken_jockey", Assert.IsType<CustomEnum>(command.Overloads[0].Parameters[0].Parser).Options);
        Entity? chicken = null;
        Entity? rider = null;
        foreach (Entity entity in fixture.Dimension.GetEntities()) {
            if (entity.Type?.Identifier == "minecraft:chicken") chicken = entity;
            if (entity.Type?.Identifier == "minecraft:zombie") rider = entity;
        }

        Assert.NotNull(chicken);
        Assert.NotNull(rider);
        Assert.True(rider.Flags.Get(ActorFlag.Baby));
        Assert.Equal(0.5f, rider.Scale);
        Assert.True(rider.Flags.Get(ActorFlag.Riding));
        Assert.False(chicken.Flags.Get(ActorFlag.NoAi));
        Assert.Equal(1, chicken.GetTrait<RideableTrait>()!.RiderCount);
        EntityRidingTrait jockey = rider.GetTrait<EntityRidingTrait>()!;
        Assert.Same(chicken, jockey.Vehicle);
        float seatY = chicken.Position.Y + 0.4f + rider.GetCollisionHeight() * 0.5f;
        Assert.Equal(seatY, rider.Position.Y);
        chicken.StorageId = 20;
        rider.StorageId = 21;
        CompoundTag savedRider = new EntityRegistry().Save(rider);
        Assert.Equal(20, savedRider.Get<LongTag>("RidingVehicle")!.Value);
        Entity loadedRider = new EntityRegistry().Load(savedRider);
        Assert.Equal(20, loadedRider.RidingVehicleStorageId);
        EntityMovementTrait riderMovement = new(rider);
        EntityMovementTrait chickenMovement = new(chicken);
        rider.AddTrait(riderMovement);
        chicken.AddTrait(chickenMovement);

        chicken.Position.X = 4.5f;
        chicken.Position.Y = 5;
        riderMovement.AiMotionX = 0.12f;
        riderMovement.AiMotionZ = -0.04f;
        jockey.Tick();
        Assert.Equal(chicken.Position.X, rider.Position.X);
        Assert.Equal(chicken.Position.Y + 0.4f + rider.GetCollisionHeight() * 0.5f, rider.Position.Y);
        Assert.Equal(0.12f, chickenMovement.AiMotionX);
        Assert.Equal(-0.04f, chickenMovement.AiMotionZ);

        PlayerChunkRenderingTrait rendering = new(fixture.CreatePlayer());
        MultiplayerFixture.LoadedChunks(rendering).Add(0);
        List<DataPacket> packets = [];
        rendering.UpdateEntities(fixture.Dimension.GetEntities(), packets.Add);
        AddActorPacket riderSpawn = packets
            .OfType<AddActorPacket>()
            .Single(packet => packet.RuntimeId == rider.RuntimeId);
        Assert.True(packets.IndexOf(riderSpawn) < packets.FindIndex(packet => packet is SetActorLinkPacket));
        Assert.Empty(riderSpawn.Links);
        Assert.Equal(0.5f, Assert.IsType<float>(riderSpawn.ActorData.Single(data => data.Id == (uint)ActorDataId.Scale).Value));
        Vec3 riderSeat = Assert.IsType<Vec3>(riderSpawn.ActorData.Single(data => data.Id == (uint)ActorDataId.RiderSeatPosition).Value);
        Assert.Equal(0, riderSeat.X);
        Assert.Equal(0.4f, riderSeat.Y);
        Assert.Equal(0, riderSeat.Z);
        Assert.Equal(0.3f, rider.CollisionWidth);
        Assert.Equal(0.95f, rider.CollisionHeight);
        Assert.Equal(0.6f, Assert.IsType<float>(riderSpawn.ActorData.Single(data => data.Id == (uint)ActorDataId.BoundingBoxWidth).Value));
        Assert.Equal(1.9f, Assert.IsType<float>(riderSpawn.ActorData.Single(data => data.Id == (uint)ActorDataId.BoundingBoxHeight).Value));
        RaycastHit? headHit = fixture.Dimension.Raycast(
            new Vec3 { X = rider.Position.X, Y = rider.Position.Y + 0.9f, Z = rider.Position.Z },
            new Vec3 { X = 0, Y = -1, Z = 0 }, 0.1f,
            new RaycastOptions { Blocks = false }
        );
        Assert.Same(rider, headHit?.Entity);
        int linkIndex = packets.FindIndex(packet => packet is SetActorLinkPacket);
        int chickenSpawnIndex = packets.FindIndex(packet => packet is AddActorPacket add && add.RuntimeId == chicken.RuntimeId);
        Assert.True(chickenSpawnIndex < linkIndex);
        int positionIndex = packets.FindIndex(packet => packet is MoveActorAbsolutePacket move &&
            move.MoveData.ActorRuntimeId == rider.RuntimeId);
        Assert.True(positionIndex > linkIndex);
        MoveActorAbsolutePacket positionUpdate = Assert.IsType<MoveActorAbsolutePacket>(packets[positionIndex]);
        Assert.Equal((byte)0x02, positionUpdate.MoveData.Header);
        Assert.Equal(rider.Position.Y, positionUpdate.MoveData.Position.Y);
        ActorLink link = Assert.Single(packets.OfType<SetActorLinkPacket>()).Link;
        Assert.Equal(chicken.UniqueId, link.TargetA);
        Assert.Equal(rider.UniqueId, link.TargetB);
        Assert.Equal(ActorLinkType.Riding, link.Type);
    }

    [Fact]
    public void JockeyRestoresBabyAndRidingStateAfterWorldReload() {
        InMemoryProvider provider = new();
        ChunkGeneratorRegistry generators = new();
        generators.Register<VoidGenerator>("void");
        generators.SetDefault("void");

        using (World world = new("test:jockey-save", generators, provider: provider)) {
            Dimension dimension = world.CreateDimension("minecraft:overworld");
            dimension.GetOrCreateChunk(0, 0);
            Entity chicken = new("minecraft:chicken");
            chicken.Position.X = 2.5f;
            chicken.Position.Y = 1;
            chicken.Position.Z = 2.5f;
            chicken.Spawn(dimension);
            Entity rider = new("minecraft:zombie");
            rider.Position.X = chicken.Position.X;
            rider.Position.Y = chicken.Position.Y;
            rider.Position.Z = chicken.Position.Z;
            rider.SetFlag(ActorFlag.Baby, true);
            Assert.True(chicken.GetTrait<RideableTrait>()!.AttachRider(rider));
            rider.Spawn(dimension);

            Assert.NotNull(chicken.StorageId);
            Assert.NotNull(rider.StorageId);
            Assert.True(dimension.FlushStorage());
            Assert.Equal(2, provider.ReadEntities(new ChunkStorageKey(DimensionType.Overworld, "minecraft:overworld", true, 0, 0)).Length);
        }

        using World resumed = new("test:jockey-save", generators, provider: provider);
        Dimension resumedDimension = resumed.CreateDimension("minecraft:overworld");
        resumedDimension.AddTickingArea("jockey-load", [new ChunkPos { X = 0, Z = 0 }]);
        Assert.Equal(ChunkRequestStatus.Queued, resumedDimension.Request(0, 0));
        Stopwatch wait = Stopwatch.StartNew();
        while (resumedDimension.GetEntities().Length < 2 && wait.Elapsed < TimeSpan.FromSeconds(15)) {
            resumedDimension.Tick();
            Thread.Sleep(1);
        }

        Assert.NotNull(resumedDimension.GetChunk(0, 0));
        Entity? restoredChicken = null;
        Entity? restoredRider = null;
        foreach (Entity entity in resumedDimension.GetEntities()) {
            if (entity.Type?.Identifier == "minecraft:chicken") restoredChicken = entity;
            if (entity.Type?.Identifier == "minecraft:zombie") restoredRider = entity;
        }
        Assert.NotNull(restoredChicken);
        Assert.NotNull(restoredRider);
        Assert.True(restoredRider.Flags.Get(ActorFlag.Baby));
        Assert.Equal(0.5f, restoredRider.Scale);
        Assert.True(restoredRider.Flags.Get(ActorFlag.Riding));
        Assert.False(restoredChicken.Flags.Get(ActorFlag.NoAi));
        Assert.Equal(1, restoredChicken.GetTrait<RideableTrait>()!.RiderCount);
        Assert.Same(restoredChicken, restoredRider.GetTrait<EntityRidingTrait>()!.Vehicle);
        Assert.Equal(restoredChicken.Position.Y + 0.4f + restoredRider.GetCollisionHeight() * 0.5f, restoredRider.Position.Y);
    }
}
