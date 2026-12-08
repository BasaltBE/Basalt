using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Traits;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class EntityAiStrollTests {
    [Fact]
    public void FailedChanceRollLeavesNextEvaluationEligible() {
        using MultiplayerFixture fixture = new();
        Entity cow = new("minecraft:cow");
        EntityMovementTrait movement = new(cow) { Grounded = true };
        RandomStrollGoal goal = new(6, 0, 120, 4, 1, 0.8f);
        EntityGoalState state = new() { RandomState = 0x12345678 };

        Assert.False(goal.CanStart(cow, fixture.Dimension, movement, ref state, 10));
        Assert.Equal(0UL, state.NextDecisionTick);
        Assert.Equal(0f, state.Speed);

        Assert.False(goal.CanStart(cow, fixture.Dimension, movement, ref state, 14));
        Assert.Equal(0UL, state.NextDecisionTick);
    }

    [Fact]
    public void SuccessfulChanceRollMovesCowTowardSafeGroundDestination() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 0; x <= 10; x++) {
            for (int z = 0; z <= 10; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }

        Entity cow = new("minecraft:cow");
        cow.Position.X = 5.5f;
        cow.Position.Y = 1;
        cow.Position.Z = 5.5f;
        EntityMovementTrait movement = new(cow);
        cow.AddTrait(movement);
        cow.Spawn(fixture.Dimension);
        movement.Grounded = true;

        RandomStrollGoal goal = new(6, 0, 120, 4, 1, 0.8f);
        EntityGoalState state = new() { RandomState = 1 };
        Assert.True(goal.CanStart(cow, fixture.Dimension, movement, ref state, 10));
        Assert.Equal(1f, state.DestinationY);
        Assert.InRange(state.DestinationX, 1.5f, 9.5f);
        Assert.InRange(state.DestinationZ, 1.5f, 9.5f);

        float startX = cow.Position.X;
        float startZ = cow.Position.Z;
        goal.Tick(cow, movement, ref state, 10);
        float speed = MathF.Sqrt(movement.AiMotionX * movement.AiMotionX + movement.AiMotionZ * movement.AiMotionZ);
        Assert.Equal(movement.MovementSpeed * 0.8f, speed, 5);

        movement.Tick();
        float progress = (cow.Position.X - startX) * (state.DestinationX - startX) +
            (cow.Position.Z - startZ) * (state.DestinationZ - startZ);
        Assert.True(progress > 0);
        Assert.Equal(1f, cow.Position.Y);
    }
}
