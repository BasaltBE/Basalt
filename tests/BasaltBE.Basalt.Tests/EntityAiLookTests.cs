using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Traits;
using Xunit;

namespace BasaltBE.Basalt.Tests;

public sealed class EntityAiLookTests {
    [Fact]
    public void MovementFacingTurnsOverSeveralTicks() {
        Entity cow = new("minecraft:cow");
        cow.Rotation.Y = 90;
        EntityMovementTrait movement = new(cow) { AiMotionX = 1 };

        movement.FaceAiMovement();
        Assert.Equal(30f, MathF.Abs(cow.Rotation.Y - 90));
        Assert.Equal(cow.Rotation.Y, cow.HeadRotation);

        for (int tick = 1; tick < 6; tick++) movement.FaceAiMovement();
        Assert.Equal(-90f, cow.Rotation.Y, 4);
    }

    [Fact]
    public void MovementFacingTakesShortestTurnAcrossYawBoundary() {
        Entity cow = new("minecraft:cow");
        cow.Rotation.Y = 170;
        EntityMovementTrait movement = new(cow) { AiMotionX = 0.17f, AiMotionZ = -1 };

        movement.FaceAiMovement();

        Assert.InRange(cow.Rotation.Y, -171f, -169f);
        Assert.Equal(cow.Rotation.Y, cow.HeadRotation);
    }

    [Fact]
    public void LookingAtPlayerDoesNotTurnBodyAwayFromMovementDirection() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        player.Position.X = 0.5f;
        player.Position.Z = 3.5f;
        fixture.World.AddPlayer(player);

        Entity entity = new("minecraft:zombie");
        entity.Position.X = 0.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 0.5f;
        entity.Rotation.Y = 180;
        EntityMovementTrait movement = new(entity);
        entity.AddTrait(movement);
        entity.Spawn(fixture.Dimension);

        LookAtPlayerGoal goal = new(7, 0, 6, 360, 1, 20, 40);
        EntityGoalState state = default;
        goal.Tick(entity, movement, ref state, 0);

        Assert.Equal(180, entity.Rotation.Y);
        Assert.Equal(0, entity.HeadRotation);
    }

    [Fact]
    public void LookAtPlayerStopsAndWaitsBeforeStartingAgain() {
        using MultiplayerFixture fixture = new();
        Player player = fixture.CreatePlayer();
        player.Position.X = 0.5f;
        player.Position.Z = 3.5f;
        fixture.World.AddPlayer(player);

        Entity entity = new("minecraft:chicken");
        entity.Position.X = 0.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 0.5f;
        entity.Rotation.Y = 90;
        entity.HeadRotation = 90;
        EntityMovementTrait movement = new(entity);
        entity.AddTrait(movement);
        entity.Spawn(fixture.Dimension);

        LookAtPlayerGoal goal = new(7, 0, 6, 360, 1, 20, 20);
        EntityGoalState state = default;
        state.RandomState = 1;
        Assert.True(goal.CanStart(entity, fixture.Dimension, movement, ref state, 0));
        goal.Tick(entity, movement, ref state, 0);
        Assert.NotEqual(entity.Rotation.Y, entity.HeadRotation);
        Assert.False(goal.CanContinue(entity, fixture.Dimension, movement, ref state, 20));

        goal.Stop(entity, ref state, 20);

        Assert.Equal(entity.Rotation.Y, entity.HeadRotation);
        Assert.False(goal.CanStart(entity, fixture.Dimension, movement, ref state, 21));
        Assert.True(goal.CanStart(entity, fixture.Dimension, movement, ref state, 100));
    }
}
