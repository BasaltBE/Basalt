using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types.Components;
using BasaltBE.Protocol.Enums;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class EntityAiChaseTests {
    [Fact]
    public void ChaseGoalDoesNotTargetCreativePlayers() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        player.GameType = GameType.Creative;
        fixture.World.AddPlayer(player);

        Entity zombie = new("minecraft:zombie");
        zombie.Position.X = 0.5f;
        zombie.Position.Y = 1;
        zombie.Position.Z = 0.5f;
        EntityMovementTrait movement = new(zombie);
        zombie.AddTrait(movement);
        zombie.Spawn(fixture.Dimension);

        ChasePlayerGoal goal = new(2, 0, [new EntityTypeFilter()], 3);
        EntityGoalState state = default;

        Assert.False(goal.CanStart(zombie, fixture.Dimension, movement, ref state, 0));
    }

    [Fact]
    public void ChaseGoalUsesReducedSpeedCap() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        player.Position.X = 8.5f;
        player.Position.Y = 1;
        player.Position.Z = 0.5f;
        fixture.World.AddPlayer(player);

        Entity zombie = new("minecraft:zombie");
        zombie.Position.X = 0.5f;
        zombie.Position.Y = 1;
        zombie.Position.Z = 0.5f;
        EntityMovementTrait movement = new(zombie);
        zombie.AddTrait(movement);
        zombie.Spawn(fixture.Dimension);

        ChasePlayerGoal goal = new(2, 0, [new EntityTypeFilter()], 3);
        EntityGoalState state = default;

        Assert.True(goal.CanStart(zombie, fixture.Dimension, movement, ref state, 0));
        Assert.Equal(0.15f, state.Speed);
    }

    [Fact]
    public void FleeGoalUsesHigherSpeedThanChaseGoal() {
        using MultiplayerFixture fixture = new();
        Entity villager = new("minecraft:villager_v2");
        villager.Position.X = 0.5f;
        villager.Position.Y = 1;
        villager.Position.Z = 0.5f;
        EntityMovementTrait movement = new(villager);
        villager.AddTrait(movement);
        villager.Spawn(fixture.Dimension);

        Entity zombie = new("minecraft:zombie");
        zombie.Position.X = 2.5f;
        zombie.Position.Y = 1;
        zombie.Position.Z = 0.5f;
        zombie.Spawn(fixture.Dimension);

        ChasePlayerGoal goal = new(1, 0, [new EntityTypeFilter()], 0, speedMultiplier: 0.6f, flee: true);
        EntityGoalState state = default;

        Assert.Equal(0.5f, movement.MovementSpeed);
        Assert.True(goal.CanStart(villager, fixture.Dimension, movement, ref state, 0));
        Assert.Equal(0.3f, state.Speed);
        float fleeDestinationX = state.DestinationX;

        zombie.Position.X = 9.5f;
        zombie.OnMove();
        Assert.True(goal.CanContinue(villager, fixture.Dimension, movement, ref state, 1));
        Assert.Equal(fleeDestinationX, state.DestinationX);

        zombie.Position.X = 15.5f;
        zombie.OnMove();
        Assert.True(goal.CanContinue(villager, fixture.Dimension, movement, ref state, 2));

        zombie.Position.X = 17.5f;
        zombie.OnMove();
        Assert.False(goal.CanContinue(villager, fixture.Dimension, movement, ref state, 3));
    }

    [Fact]
    public void FleeGoalMovesAwayFromNearbyThreatOnDirectPath() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = -10; x < 16; x++) {
            for (int z = -10; z < 16; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }

        Entity villager = new("minecraft:villager_v2");
        villager.Position.X = 2.5f;
        villager.Position.Y = 1;
        villager.Position.Z = 2.5f;
        EntityMovementTrait movement = new(villager);
        villager.AddTrait(movement);
        villager.Spawn(fixture.Dimension);

        Entity zombie = new("minecraft:zombie");
        zombie.Position.X = 4.5f;
        zombie.Position.Y = 1;
        zombie.Position.Z = 2.5f;
        zombie.Spawn(fixture.Dimension);

        ChasePlayerGoal goal = new(1, 0, [new EntityTypeFilter()], 0, flee: true, fleeDistance: 8);
        EntityGoalState state = default;

        Assert.True(goal.CanStart(villager, fixture.Dimension, movement, ref state, 0));
        goal.Tick(villager, movement, ref state, 0);

        Assert.True(state.DirectPath);
        Assert.True(movement.AiMotionX < 0);
        Assert.True(movement.AiMotionX * (villager.Position.X - zombie.Position.X) > 0);

        villager.Position.X -= 0.2f;
        villager.OnMove();
        Assert.True(goal.CanContinue(villager, fixture.Dimension, movement, ref state, 1));
        goal.Tick(villager, movement, ref state, 1);

        Assert.True(movement.AiMotionX < 0);
        Assert.Equal(0, movement.AiMotionZ, 5);
    }

    [Fact]
    public void PunchKnockbackKeepsLaunchHeightAndPausesAiSteering() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        player.Position.X = 0.5f;
        player.Position.Z = 0.5f;
        fixture.World.AddPlayer(player);

        Entity zombie = new("minecraft:zombie");
        zombie.Position.X = 2.5f;
        zombie.Position.Y = 1;
        zombie.Position.Z = 0.5f;
        zombie.AddTrait(new EntityHealthTrait(zombie));
        EntityMovementTrait movement = new(zombie);
        zombie.AddTrait(movement);
        zombie.Spawn(fixture.Dimension);
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 0; x < 5; x++) {
            for (int z = 0; z < 5; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }

        BasaltBE.Protocol.Types.Vec3 movingKnockback = new();
        movement.AiMotionX = 0.1f;
        Assert.True(movement.CalculateKnockback(player, movingKnockback));
        Assert.Equal(0.4f, movingKnockback.X, 5);
        Assert.Equal(0.4f, movingKnockback.Y, 5);

        movement.AiMotionX = 0;
        Assert.True(zombie.GetTrait<EntityHealthTrait>()!.ApplyDamage(1, EntityDamageCause.Entity, player));
        Assert.Equal(EntityMovementTrait.KnockbackVertical, movement.Motion.Y);
        Assert.True(movement.Motion.X > 0);
        Assert.Equal(zombie.SimulationAge + 10, movement.KnockbackUntilTick);

        zombie.SetFlag(ActorFlag.HasGravity, false);
        movement.Motion.X = 0.3f;
        movement.Motion.Y = 0;
        movement.AiMotionX = -0.15f;
        float startX = zombie.Position.X;
        movement.Tick();

        Assert.InRange(zombie.Position.X - startX, 0.29f, 0.3f);
    }

    [Fact]
    public void RepeatedHitsMatchPocketMineKnockbackAndDamageCooldown() {
        using MultiplayerFixture fixture = new();
        Entity attacker = new("minecraft:zombie");
        attacker.Spawn(fixture.Dimension);

        Entity victim = new("minecraft:zombie");
        victim.Position.X = attacker.Position.X + 2;
        victim.Position.Z = attacker.Position.Z;
        EntityHealthTrait health = new(victim);
        EntityMovementTrait movement = new(victim);
        victim.AddTrait(health);
        victim.AddTrait(movement);
        victim.Spawn(fixture.Dimension);
        float startHealth = health.Current;

        for (ulong tick = 0; tick <= 20; tick++) {
            victim.SimulationAge = tick;
            movement.Motion.X = tick == 0 ? 0 : 0.2f;
            movement.Motion.Y = tick == 0 ? 0 : 0.3f;
            movement.Motion.Z = tick == 0 ? 0 : 0.1f;

            bool cold = tick % 10 == 0;
            Assert.Equal(cold || tick == 2, health.ApplyDamage(tick == 2 ? 3 : 1, EntityDamageCause.Entity, attacker));
            Assert.Equal(tick == 0 ? 0.4f : cold ? 0.5f : 0.2f, movement.Motion.X, 6);
            Assert.Equal(cold ? 0.4f : 0.3f, movement.Motion.Y, 6);
            Assert.Equal(tick == 0 ? 0 : cold ? 0.05f : 0.1f, movement.Motion.Z, 6);
            Assert.Equal(startHealth - (tick < 2 ? 1 : 3 + (int)(tick / 10)), health.Current, 6);
        }
    }

    [Fact]
    public void KnockbackUsesFallingVelocityAndSkipsCoincidentHits() {
        Entity source = new("minecraft:zombie");
        Entity victim = new("minecraft:zombie");
        EntityMovementTrait movement = new(victim);
        BasaltBE.Protocol.Types.Vec3 velocity = new();
        Assert.False(movement.CalculateKnockback(source, velocity));

        victim.Position.X += 2;
        movement.Motion.X = 0.2f;
        movement.Motion.Y = -0.2f;
        movement.Motion.Z = 0.1f;
        Assert.True(movement.CalculateKnockback(source, velocity));
        Assert.Equal(0.5f, velocity.X, 6);
        Assert.Equal(0.3f, velocity.Y, 6);
        Assert.Equal(0.05f, velocity.Z, 6);
    }
}
