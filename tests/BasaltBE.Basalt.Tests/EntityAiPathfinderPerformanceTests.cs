using System.Diagnostics;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.AI;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Types.Components;
using Xunit;
using Xunit.Abstractions;

namespace BasaltBE.Basalt.Tests;

public sealed class EntityAiPathfinderPerformanceTests(ITestOutputHelper output) {
    private const int WarmupSearches = 200;
    private const int MeasuredSearches = 1000;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PathfinderCost(bool wall) {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = -16; x < 32; x++) {
            for (int z = -16; z < 32; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }
        if (wall) {
            for (int z = -8; z <= 16; z++) {
                for (int y = 1; y <= 3; y++) fixture.Dimension.SetPermutation(8, y, z, stone);
            }
        }

        Entity entity = new("minecraft:cow");
        entity.Position.X = 1.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 1.5f;
        EntityGoalState state = default;
        double[] milliseconds = new double[MeasuredSearches];
        long allocatedBytes = 0;
        int totalPathNodes = 0;
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        for (int search = 0; search < WarmupSearches + MeasuredSearches; search++) {
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            EntityPathfinder.FindPath(entity, fixture.Dimension, 14.5f, 1, 1.5f, 2.25f, ref state);
            double elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            if (state.DirectPath) Assert.Equal(0, state.PathLength);
            else Assert.True(state.PathLength > 0);
            if (wall) {
                Assert.False(state.DirectPath);
                bool passedWallEnd = false;
                float previousX = entity.Position.X;
                float previousZ = entity.Position.Z;
                for (int index = 0; index < state.PathLength; index++) {
                    var node = state.Path![index];
                    if (node.Z < -8 || node.Z > 16) passedWallEnd = true;
                    Assert.False(node.X == 8 && node.Z is >= -8 and <= 16 && node.Y is >= 1 and <= 3);
                    if (node.Y == (int)MathF.Floor(entity.Position.Y)) {
                        float nextX = node.X + 0.5f;
                        float nextZ = node.Z + 0.5f;
                        int samples = Math.Max((int)MathF.Abs(nextX - previousX), (int)MathF.Abs(nextZ - previousZ)) * 4;
                        for (int sample = 1; sample <= samples; sample++) {
                            float progress = (float)sample / samples;
                            int x = (int)MathF.Floor(previousX + (nextX - previousX) * progress);
                            int z = (int)MathF.Floor(previousZ + (nextZ - previousZ) * progress);
                            Assert.True(RandomStrollGoal.SafePosition(fixture.Dimension, x, node.Y, z, entity.CollisionWidth,
                                entity.GetCollisionHeight()));
                        }
                        previousX = nextX;
                        previousZ = nextZ;
                    }
                }
                Assert.True(passedWallEnd);
                var end = state.Path![state.PathLength - 1];
                float dx = end.X + 0.5f - 14.5f;
                float dy = end.Y - 1;
                float dz = end.Z + 0.5f - 1.5f;
                Assert.True(dx * dx + dy * dy + dz * dz <= 2.25f);
            }
            totalPathNodes += state.PathLength;
            if (search < WarmupSearches) continue;
            milliseconds[search - WarmupSearches] = elapsed;
            allocatedBytes += allocated;
        }

        Array.Sort(milliseconds);
        output.WriteLine(
            $"wall: {wall}, searches: {MeasuredSearches}, route nodes/search: {(double)totalPathNodes / (WarmupSearches + MeasuredSearches):F1}, " +
            $"median: {milliseconds[500]:F3} ms, p95: {milliseconds[950]:F3} ms, p99: {milliseconds[990]:F3} ms, max: {milliseconds[^1]:F3} ms, " +
            $"allocation: {(double)allocatedBytes / MeasuredSearches:F0} B/search, " +
            $"GC: {GC.CollectionCount(0) - gen0}/{GC.CollectionCount(1) - gen1}/{GC.CollectionCount(2) - gen2}");
    }

    [Fact]
    public void PathfinderUsesDirectSteeringOnClearDiagonalRoutes() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = -16; x < 32; x++) {
            for (int z = -16; z < 32; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }

        Entity entity = new("minecraft:zombie");
        entity.Position.X = 1.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 1.5f;
        EntityGoalState state = default;

        EntityPathfinder.FindPath(entity, fixture.Dimension, 14.5f, 1, 8.5f, 2.25f, ref state);

        Assert.True(state.DirectPath);
        Assert.Equal(0, state.PathLength);
    }

    [Fact]
    public void PathfinderJumpsUpAStepToContinueMoving() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 1; x <= 6; x++) fixture.Dimension.SetPermutation(x, 0, 1, stone);
        fixture.Dimension.SetPermutation(3, 1, 1, stone);
        fixture.Dimension.SetPermutation(4, 1, 1, stone);

        Entity entity = new("minecraft:cow");
        entity.Position.X = 2.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 1.5f;
        EntityMovementTrait movement = new(entity);
        entity.AddTrait(movement);
        entity.Spawn(fixture.Dimension);
        movement.Grounded = true;

        EntityGoalState state = default;
        EntityPathfinder.FindPath(entity, fixture.Dimension, 4.5f, 2, 1.5f, 0.16f, ref state);
        Assert.True(state.PathLength > 0);
        bool routeClimbs = false;
        for (int index = 0; index < state.PathLength; index++)
            if (state.Path![index].Y == 2) routeClimbs = true;
        Assert.True(routeClimbs);
        Assert.Equal((4, 2, 1), state.Path![state.PathLength - 1]);

        state.Speed = 0.12f;
        state.DestinationX = 4.5f;
        state.DestinationY = 2;
        state.DestinationZ = 1.5f;
        RandomStrollGoal goal = new(6, 0, 120, 10, 1, 1);
        goal.Tick(entity, movement, ref state, 0);
        Assert.True(movement.AiJump);
        movement.Tick();
        Assert.True(entity.Position.Y > 1);

        float maximumY = entity.Position.Y;
        for (ulong tick = 1; tick < 80; tick++) {
            if (!goal.CanContinue(entity, fixture.Dimension, movement, ref state, tick)) break;
            goal.Tick(entity, movement, ref state, tick);
            movement.Tick();
            maximumY = MathF.Max(maximumY, entity.Position.Y);
        }

        Assert.True(maximumY >= 2);
        Assert.InRange(entity.Position.X, 4.05f, 4.95f);
        Assert.InRange(entity.Position.Y, 1.9f, 2.1f);
        Assert.True(movement.Grounded);
    }

    [Fact]
    public void PathfinderWalksDownOneBlockAndLands() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 1; x <= 6; x++) fixture.Dimension.SetPermutation(x, 0, 1, stone);
        fixture.Dimension.SetPermutation(1, 1, 1, stone);
        fixture.Dimension.SetPermutation(2, 1, 1, stone);

        Entity entity = new("minecraft:cow");
        entity.Position.X = 2.5f;
        entity.Position.Y = 2;
        entity.Position.Z = 1.5f;
        EntityMovementTrait movement = new(entity);
        entity.AddTrait(movement);
        entity.Spawn(fixture.Dimension);
        movement.Grounded = true;

        EntityGoalState state = default;
        EntityPathfinder.FindPath(entity, fixture.Dimension, 4.5f, 1, 1.5f, 0.16f, ref state);
        Assert.True(state.PathLength > 0);
        bool routeDescends = false;
        for (int index = 0; index < state.PathLength; index++)
            if (state.Path![index].Y == 1) routeDescends = true;
        Assert.True(routeDescends);
        Assert.Equal((4, 1, 1), state.Path![state.PathLength - 1]);

        state.Speed = 0.12f;
        state.DestinationX = 4.5f;
        state.DestinationY = 1;
        state.DestinationZ = 1.5f;
        RandomStrollGoal goal = new(6, 0, 120, 10, 1, 1);
        for (ulong tick = 0; tick < 80; tick++) {
            if (!goal.CanContinue(entity, fixture.Dimension, movement, ref state, tick)) break;
            goal.Tick(entity, movement, ref state, tick);
            movement.Tick();
        }

        Assert.InRange(entity.Position.X, 4.05f, 4.95f);
        Assert.InRange(entity.Position.Y, 0.9f, 1.1f);
        Assert.True(movement.Grounded);
    }

    [Fact]
    public void PathfinderRoutesAroundBlockedDiagonalCorner() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 0; x <= 3; x++) {
            for (int z = 0; z <= 3; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }
        fixture.Dimension.SetPermutation(2, 1, 1, stone);
        fixture.Dimension.SetPermutation(1, 1, 2, stone);

        Entity entity = new("minecraft:cow");
        entity.Position.X = 1.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 1.5f;
        EntityGoalState state = default;
        EntityPathfinder.FindPath(entity, fixture.Dimension, 2.5f, 1, 2.5f, 0.16f, ref state);

        Assert.True(state.PathLength > 0);
        var path = state.Path!;
        Assert.NotEqual((2, 1, 2), path[0]);
        for (int index = 0; index < state.PathLength; index++) {
            Assert.NotEqual((2, 1, 1), path[index]);
            Assert.NotEqual((1, 1, 2), path[index]);
        }
        Assert.Equal((2, 1, 2), path[state.PathLength - 1]);
    }

    [Fact]
    public void PathfinderApproachesRaisedCornerFromTheSide() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 2; x <= 3; x++) {
            for (int z = 2; z <= 3; z++) {
                fixture.Dimension.SetPermutation(x, 0, z, stone);
                if (x != 2 || z != 2) fixture.Dimension.SetPermutation(x, 1, z, stone);
            }
        }

        Entity cow = new("minecraft:cow");
        cow.Position.X = 2.5f;
        cow.Position.Y = 1;
        cow.Position.Z = 2.5f;
        EntityGoalState state = default;
        EntityPathfinder.FindPath(cow, fixture.Dimension, 3.5f, 2, 3.5f, 0, ref state);

        Assert.False(state.DirectPath);
        Assert.True(state.PathLength >= 2);
        var first = state.Path![0];
        Assert.Equal(1, Math.Abs(first.X - 2) + Math.Abs(first.Z - 2));
        Assert.Equal(2, first.Y);
        Assert.Equal((3, 2, 3), state.Path[state.PathLength - 1]);
    }

    [Fact]
    public void PathfinderRejectsUnsupportedDestinationInSameCell() {
        using MultiplayerFixture fixture = new();
        Entity cow = new("minecraft:cow");
        cow.Position.X = 2.5f;
        cow.Position.Y = 10;
        cow.Position.Z = 2.5f;
        EntityGoalState state = default;

        EntityPathfinder.FindPath(cow, fixture.Dimension, 2.7f, 10, 2.7f, 0, ref state);

        Assert.False(state.DirectPath);
        Assert.Equal(0, state.PathLength);
    }

    [Fact]
    public void PathfinderClearsOldRouteOnInvalidDestination() {
        using MultiplayerFixture fixture = new();
        Entity cow = new("minecraft:cow");
        EntityGoalState state = new() { DirectPath = true, PathIndex = 2, PathLength = 4 };

        EntityPathfinder.FindPath(cow, fixture.Dimension, float.NaN, 1, 1, 0, ref state);

        Assert.False(state.DirectPath);
        Assert.Equal(0, state.PathLength);
        Assert.Equal(0, state.PathIndex);
    }

    [Fact]
    public void DirectSteeringUsesTheDestinationThatWasChecked() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 1; x <= 5; x++) fixture.Dimension.SetPermutation(x, 0, 1, stone);

        Entity cow = new("minecraft:cow");
        cow.Position.X = 1.9f;
        cow.Position.Y = 1;
        cow.Position.Z = 1.5f;
        EntityMovementTrait movement = new(cow);
        EntityGoalState state = new() { Speed = 0.2f, DestinationX = 1.9f, DestinationZ = 5.5f };
        EntityPathfinder.FindPath(cow, fixture.Dimension, 5.25f, 1, 1.5f, 0, ref state);

        Assert.True(state.DirectPath);
        EntityPathfinder.FollowRoute(cow, movement, ref state);
        Assert.Equal(0.2f, movement.AiMotionX, 5);
        Assert.Equal(0f, movement.AiMotionZ);
    }

    [Fact]
    public void RouteFollowerCanJumpTowardWaypointDirectlyAbove() {
        Entity cow = new("minecraft:cow");
        cow.Position.X = 2.5f;
        cow.Position.Y = 1;
        cow.Position.Z = 2.5f;
        EntityMovementTrait movement = new(cow) { Grounded = true };
        EntityGoalState state = new() { Speed = 0.2f, Path = [(2, 2, 2)], PathLength = 1 };

        EntityPathfinder.FollowRoute(cow, movement, ref state);

        Assert.True(movement.AiJump);
        Assert.Equal(0, state.PathIndex);
    }

    [Fact]
    public void PathfinderDoesNotLoadOrCrossIntoAnUnloadedChunk() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 0; x < 16; x++) {
            for (int z = 0; z < 16; z++) fixture.Dimension.SetPermutation(x, 0, z, stone);
        }

        Entity entity = new("minecraft:cow");
        entity.Position.X = 14.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 1.5f;
        EntityGoalState state = default;
        EntityPathfinder.FindPath(entity, fixture.Dimension, 17.5f, 1, 1.5f, 2.25f, ref state);

        Assert.True(state.PathLength > 0);
        var path = state.Path!;
        for (int index = 0; index < state.PathLength; index++) Assert.InRange(path[index].X, 0, 15);
        Assert.Null(fixture.Dimension.GetChunk(1, 0));
    }

    [Fact]
    public void ChaseGoalJumpsUpOneBlockToReachTarget() {
        using MultiplayerFixture fixture = new();
        BlockPermutation stone = BlockPalette.FindDefaultPermutation("minecraft:stone")!;
        for (int x = 1; x <= 10; x++) fixture.Dimension.SetPermutation(x, 0, 1, stone);
        for (int x = 3; x <= 8; x++) fixture.Dimension.SetPermutation(x, 1, 1, stone);

        Entity target = new("minecraft:pig");
        target.Position.X = 8.5f;
        target.Position.Y = 2;
        target.Position.Z = 1.5f;
        target.Spawn(fixture.Dimension);

        Entity entity = new("minecraft:cow");
        entity.Position.X = 2.5f;
        entity.Position.Y = 1;
        entity.Position.Z = 1.5f;
        EntityMovementTrait movement = new(entity);
        entity.AddTrait(movement);
        entity.Spawn(fixture.Dimension);
        movement.Grounded = true;

        ChasePlayerGoal goal = new(1, 0, [new EntityTypeFilter()], 0, detectionRange: 12, speedMultiplier: 1);
        EntityGoalState state = default;
        Assert.True(goal.CanStart(entity, fixture.Dimension, movement, ref state, 0));

        float maximumY = entity.Position.Y;
        bool jumped = false;
        for (ulong tick = 0; tick < 160; tick++) {
            if (!goal.CanContinue(entity, fixture.Dimension, movement, ref state, tick)) break;
            goal.Tick(entity, movement, ref state, tick);
            jumped |= movement.AiJump;
            movement.Tick();
            maximumY = MathF.Max(maximumY, entity.Position.Y);
        }

        Assert.True(jumped);
        Assert.True(maximumY >= 2);
        Assert.InRange(entity.Position.X, 6.95f, 7.55f);
        Assert.InRange(entity.Position.Y, 1.9f, 2.1f);
        Assert.True(movement.Grounded);
    }
}
