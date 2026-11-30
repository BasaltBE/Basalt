using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class EntityAiPanicTests {
    [Theory]
    [InlineData(1U, 1)]
    [InlineData(123456789U, -1)]
    public void PanicCanChooseOppositeHeadings(uint seed, int direction) {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 0; x <= 12; x++) {
            for (int z = 0; z <= 12; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }

        Entity cow = new("minecraft:cow");
        cow.Position.X = 6.5f;
        cow.Position.Y = 1;
        cow.Position.Z = 6.5f;
        cow.PanicUntil = 100;
        EntityMovementTrait movement = new(cow) { Grounded = true };
        PanicGoal goal = new(1, 0, 1.25f, null, false);
        EntityGoalState state = new() { RandomState = seed };

        Assert.True(goal.CanStart(cow, fixture.Dimension, movement, ref state, 0));
        Assert.Equal(direction, MathF.Sign(state.DestinationX - cow.Position.X));
        Assert.True((goal.Controls & EntityGoalControl.Look) != 0);
    }

    [Theory]
    [InlineData("minecraft:chicken")]
    [InlineData("minecraft:pig")]
    [InlineData("minecraft:cow")]
    [InlineData("minecraft:sheep")]
    public void HitFarmAnimalFleesUpAOneBlockRise(string identifier) {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 2; x <= 10; x++) {
            fixture.Dimension.SetPermutation(x, 0, 1, stone);
            if (x >= 3) fixture.Dimension.SetPermutation(x, 1, 1, stone);
        }

        Entity attacker = new("minecraft:pig");
        attacker.Position.X = 1.5f;
        attacker.Position.Y = 1;
        attacker.Position.Z = 1.5f;
        attacker.Spawn(fixture.Dimension);

        Entity animal = new(identifier);
        animal.Position.X = 2.5f;
        animal.Position.Y = 1;
        animal.Position.Z = 1.5f;
        EntityMovementTrait movement = new(animal);
        EntityHealthTrait health = new(animal);
        animal.AddTrait(movement);
        animal.AddTrait(health);
        animal.Spawn(fixture.Dimension);
        movement.Grounded = true;

        EntityAiProfile profile = Assert.IsType<EntityAiProfile>(EntityAiProfile.Prepare(animal.Type!));
        EntityGoalSelector selector = new(profile.Goals, animal.RuntimeId);
        Assert.True(health.ApplyDamage(1, EntityDamageCause.Entity, attacker));

        float maximumHeight = animal.Position.Y;
        bool landedOnRise = false;
        for (int tick = 0; tick < 60; tick++) {
            selector.Tick(animal, fixture.Dimension, animal.SimulationAge, movement);
            animal.Tick();
            maximumHeight = MathF.Max(maximumHeight, animal.Position.Y);
            if (animal.Position.X > 3.5f && movement.Grounded && MathF.Abs(animal.Position.Y - 2) < 0.001f)
                landedOnRise = true;
        }

        Assert.True(maximumHeight > 2);
        Assert.True(landedOnRise);
    }
}
