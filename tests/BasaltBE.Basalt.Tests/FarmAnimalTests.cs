using System.Diagnostics;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Network.Handlers;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using Xunit;
using Xunit.Abstractions;

namespace BasaltBE.Basalt.Tests;

public sealed class FarmAnimalTests(ITestOutputHelper output) {
    [Fact]
    public void AnimalsBreedAndCreateABaby() {
        using MultiplayerFixture fixture = new();
        Entity first = new("minecraft:cow");
        Entity second = new("minecraft:cow");
        FarmAnimalTrait firstTrait = new(first);
        FarmAnimalTrait secondTrait = new(second);
        first.AddTrait(firstTrait);
        second.AddTrait(secondTrait);
        first.Spawn(fixture.Dimension);
        second.Spawn(fixture.Dimension);
        Player player = fixture.CreatePlayer();
        PlayerInventoryTrait inventory = new(player);
        player.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:wheat", 2));
        ItemStack wheat = inventory.Inventory.GetItem(0)!;

        player.OnUseItemOnEntity(wheat, first, new Vec3());
        player.OnUseItemOnEntity(wheat, second, new Vec3());
        first.SimulationAge = 1;
        second.SimulationAge = 1;
        firstTrait.Tick();
        secondTrait.Tick();
        Assert.True(first.Flags.Get(ActorFlag.InLove));
        Assert.True(second.Flags.Get(ActorFlag.InLove));

        for (ulong tick = 2; tick <= 205; tick++) {
            first.SimulationAge = tick;
            second.SimulationAge = tick;
            firstTrait.Tick();
            secondTrait.Tick();
        }

        Assert.False(first.Flags.Get(ActorFlag.InLove));
        Assert.False(second.Flags.Get(ActorFlag.InLove));
        Assert.Null(inventory.Inventory.GetItem(0));
        bool babyFound = false;
        foreach (Entity entity in fixture.Dimension.GetEntities())
            if (entity.Type?.Identifier == "minecraft:cow" && entity.Flags.Get(ActorFlag.Baby)) babyFound = true;
        Assert.True(babyFound);
    }

    [Fact]
    public void InLoveAnimalsPathAroundAnObstacleAndBreed() {
        using MultiplayerFixture fixture = new();
        Entity first = new("minecraft:cow");
        Entity second = new("minecraft:cow");
        first.Position.X = 0.5f;
        second.Position.X = 8.5f;
        first.Position.Z = 0.5f;
        second.Position.Z = 0.5f;
        first.Position.Y = 1;
        second.Position.Y = 1;
        FarmAnimalTrait firstTrait = new(first);
        FarmAnimalTrait secondTrait = new(second);
        EntityMovementTrait firstMovement = new(first);
        EntityMovementTrait secondMovement = new(second);
        first.AddTrait(firstTrait);
        first.AddTrait(firstMovement);
        second.AddTrait(secondTrait);
        second.AddTrait(secondMovement);
        first.Spawn(fixture.Dimension);
        second.Spawn(fixture.Dimension);
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = -2; x < 12; x++)
            for (int z = -6; z < 7; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        for (int y = 1; y <= 2; y++)
            for (int z = -2; z <= 2; z++) fixture.Dimension.SetPermutation(4, y, z, stone);

        Player player = fixture.CreatePlayer();
        PlayerInventoryTrait inventory = new(player);
        player.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:wheat", 2));
        ItemStack wheat = inventory.Inventory.GetItem(0)!;
        player.OnUseItemOnEntity(wheat, first, new Vec3());
        player.OnUseItemOnEntity(wheat, second, new Vec3());
        for (ulong tick = 1; tick <= 450; tick++) {
            first.SimulationAge = tick;
            second.SimulationAge = tick;
            firstTrait.Tick();
            secondTrait.Tick();
            firstMovement.Tick();
            secondMovement.Tick();
        }

        Assert.True(MathF.Abs(first.Position.Z - 0.5f) > 1 || MathF.Abs(second.Position.Z - 0.5f) > 1);
        bool babyFound = false;
        foreach (Entity entity in fixture.Dimension.GetEntities())
            if (entity.Type?.Identifier == "minecraft:cow" && entity.Flags.Get(ActorFlag.Baby)) babyFound = true;
        Assert.True(babyFound);
    }

    [Fact]
    public void CowMilkingPreservesStackedBuckets() {
        using MultiplayerFixture fixture = new();
        Entity cow = new("minecraft:cow");
        cow.AddTrait(new FarmAnimalTrait(cow));
        cow.Spawn(fixture.Dimension);
        Player player = fixture.CreatePlayer();
        PlayerInventoryTrait inventory = new(player);
        player.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:bucket", 2));

        player.OnUseItemOnEntity(inventory.Inventory.GetItem(0), cow, new Vec3());

        Assert.Equal((ushort)1, inventory.Inventory.GetItem(0)!.StackSize);
        Assert.Equal("minecraft:bucket", inventory.Inventory.GetItem(0)!.Type.Identifier);
        Assert.Equal("minecraft:milk_bucket", inventory.Inventory.GetItem(1)!.Type.Identifier);
    }

    [Fact]
    public void SheepShearingDropsWoolAndSetsShearedFlag() {
        using MultiplayerFixture fixture = new();
        Entity sheep = new("minecraft:sheep");
        sheep.AddTrait(new FarmAnimalTrait(sheep));
        sheep.Spawn(fixture.Dimension);
        Player player = fixture.CreatePlayer();
        PlayerInventoryTrait inventory = new(player);
        player.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:shears"));

        player.OnUseItemOnEntity(inventory.Inventory.GetItem(0), sheep, new Vec3());

        Assert.True(sheep.Flags.Get(ActorFlag.Sheared));
        bool woolFound = false;
        foreach (Entity entity in fixture.Dimension.GetEntities())
            if (entity is ItemEntity item && item.Item.Type.Identifier == "minecraft:white_wool") woolFound = true;
        Assert.True(woolFound);
    }

    [Fact]
    public void AdultChickenLaysEggAtSavedLayTime() {
        using MultiplayerFixture fixture = new();
        Entity chicken = new("minecraft:chicken");
        FarmAnimalTrait trait = new(chicken);
        chicken.AddTrait(trait);
        CompoundTag saved = new();
        saved.Add("EggLayTime", new IntTag { Value = 1 });
        trait.Read(saved);
        chicken.Spawn(fixture.Dimension);
        chicken.SimulationAge = 1;

        trait.Tick();

        Assert.True(chicken.Flags.Get(ActorFlag.LayingEgg));
        bool eggFound = false;
        foreach (Entity entity in fixture.Dimension.GetEntities())
            if (entity is ItemEntity item && item.Item.Type.Identifier == "minecraft:egg") eggFound = true;
        Assert.True(eggFound);
    }

    [Fact]
    public void ChickenSeedTransactionsStartLoveAndBreedAfterClicksStop() {
        using MultiplayerFixture fixture = new();
        Entity chicken = new("minecraft:chicken");
        FarmAnimalTrait animal = new(chicken);
        chicken.AddTrait(animal);
        Entity mate = new("minecraft:chicken");
        FarmAnimalTrait mateAnimal = new(mate);
        mate.AddTrait(mateAnimal);

        Player player = fixture.CreatePlayer();
        player.Position.Y = 1;
        PlayerInventoryTrait inventory = new(player);
        player.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack("minecraft:wheat_seeds", 2));
        ItemStack seeds = inventory.Inventory.GetItem(0)!;
        chicken.Position.X = player.Position.X + 1;
        chicken.Position.Y = player.Position.Y;
        chicken.Position.Z = player.Position.Z;
        chicken.Spawn(fixture.Dimension);
        mate.Position.X = player.Position.X + 2;
        mate.Position.Y = player.Position.Y;
        mate.Position.Z = player.Position.Z;
        mate.Spawn(fixture.Dimension);
        InventoryTransactionHandler.ProcessTransaction(player, new ItemUseOnActorInventoryTransaction {
            RuntimeId = chicken.RuntimeId,
            ActionType = ItemUseOnActorInventoryTransactionActionType.ItemInteract,
            Slot = 0,
            Hand = HandSlot.Mainhand,
            Item = new NetworkItemStackDescriptor {
                Id = checked((short)seeds.Type.NetworkId),
                StackSize = seeds.StackSize,
                AuxValue = seeds.Metadata,
                NetIdVariant = seeds.NetId
            },
            FromPosition = player.GetHeadPosition(),
            HitPosition = new Vec3()
        }, 0, null);
        seeds = inventory.Inventory.GetItem(0)!;
        InventoryTransactionHandler.ProcessTransaction(player, new ItemUseOnActorInventoryTransaction {
            RuntimeId = mate.RuntimeId,
            ActionType = ItemUseOnActorInventoryTransactionActionType.ItemInteract,
            Slot = 0,
            Hand = HandSlot.Mainhand,
            Item = new NetworkItemStackDescriptor {
                Id = checked((short)seeds.Type.NetworkId),
                StackSize = seeds.StackSize,
                AuxValue = seeds.Metadata,
                NetIdVariant = seeds.NetId
            },
            FromPosition = player.GetHeadPosition(),
            HitPosition = new Vec3()
        }, 0, null);

        Assert.True(chicken.Flags.Get(ActorFlag.InLove));
        Assert.True(mate.Flags.Get(ActorFlag.InLove));
        Assert.Null(inventory.Inventory.GetItem(0));

        for (ulong tick = 1; tick <= 20; tick++) {
            chicken.SimulationAge = tick;
            mate.SimulationAge = tick;
            animal.Tick();
            mateAnimal.Tick();
        }

        Assert.True(chicken.Flags.Get(ActorFlag.InLove));
        Assert.True(mate.Flags.Get(ActorFlag.InLove));

        for (ulong tick = 21; tick <= 65; tick++) {
            chicken.SimulationAge = tick;
            mate.SimulationAge = tick;
            animal.Tick();
            mateAnimal.Tick();
        }

        Assert.False(chicken.Flags.Get(ActorFlag.InLove));
        Assert.False(mate.Flags.Get(ActorFlag.InLove));
        bool babyFound = false;
        foreach (Entity entity in fixture.Dimension.GetEntities())
            if (entity.Type?.Identifier == "minecraft:chicken" && entity.Flags.Get(ActorFlag.Baby)) babyFound = true;
        Assert.True(babyFound);
    }

    [Theory]
    [InlineData("minecraft:chicken", "minecraft:wheat_seeds", GameType.Survival)]
    [InlineData("minecraft:pig", "minecraft:carrot", GameType.Survival)]
    [InlineData("minecraft:cow", "minecraft:wheat", GameType.Survival)]
    [InlineData("minecraft:sheep", "minecraft:wheat", GameType.Survival)]
    [InlineData("minecraft:chicken", "minecraft:wheat_seeds", GameType.Creative)]
    [InlineData("minecraft:pig", "minecraft:carrot", GameType.Creative)]
    [InlineData("minecraft:cow", "minecraft:wheat", GameType.Creative)]
    [InlineData("minecraft:sheep", "minecraft:wheat", GameType.Creative)]
    public void FarmAnimalsFollowPlayerHoldingBreedingFood(string animal, string food, GameType gameType) {
        using MultiplayerFixture fixture = new();
        Entity entity = new(animal);
        entity.Position.X = 0.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 0.5f;
        EntityMovementTrait movement = new(entity);
        entity.AddTrait(movement);
        entity.Spawn(fixture.Dimension);
        Player player = fixture.CreatePlayer();
        player.GameType = gameType;
        player.Position.X = 8.5f;
        player.Position.Y = 1;
        player.Position.Z = 0.5f;
        fixture.World.AddPlayer(player);
        PlayerInventoryTrait inventory = new(player);
        player.AddTrait(inventory);
        inventory.Inventory.SetItem(0, new ItemStack(food));
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = -2; x < 12; x++)
            for (int z = -2; z < 4; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);

        EntityAiProfile profile = EntityAiProfile.Prepare(EntityPalette.Find(animal)!)!;
        EntityGoalSelector selector = new(profile.Goals, entity.RuntimeId);
        selector.Reset(entity, entity.RuntimeId, 0, movement);
        movement.OnSpawn();
        float startX = entity.Position.X;
        for (ulong tick = 1; tick <= 100; tick++) {
            entity.SimulationAge = tick;
            selector.Tick(entity, fixture.Dimension, tick, movement);
            movement.Tick();
        }

        Assert.True(entity.Position.X > startX + 0.5f);
    }

    [Fact]
    public void IdleAnimalTickDoesNotAllocate() {
        using MultiplayerFixture fixture = new();
        Entity pig = new("minecraft:pig");
        FarmAnimalTrait trait = new(pig);
        pig.AddTrait(trait);
        pig.Spawn(fixture.Dimension);
        const int warmupTicks = 1000;
        const int measuredTicks = 100000;
        for (int tick = 0; tick < warmupTicks; tick++) trait.Tick();

        long started = Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int tick = 0; tick < measuredTicks; tick++) trait.Tick();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        double nanosecondsPerTick = Stopwatch.GetElapsedTime(started).TotalNanoseconds / measuredTicks;

        output.WriteLine($"idle animal ticks: {measuredTicks}, time: {nanosecondsPerTick:F1} ns/tick, allocation: {allocated} B");
        Assert.Equal(0, allocated);
    }
}
