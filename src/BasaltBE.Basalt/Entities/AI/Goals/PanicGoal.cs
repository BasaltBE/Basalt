using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.AI.Goals;

internal sealed class PanicGoal(int priority, int order, float speed, string[]? damageSources, bool preferWater) : EntityGoal(priority, order) {
    private static readonly (int X, int Z)[] WaterOffsets = [(0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)];
    public override EntityGoalControl Controls => EntityGoalControl.Move | EntityGoalControl.Jump | EntityGoalControl.Look;

    public override bool CanStart(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        if (tick >= entity.PanicUntil || tick < state.PathTick || tick < movement.KnockbackUntilTick || !movement.Grounded ||
            damageSources is { Length: > 0 } && Array.IndexOf(damageSources, "all") < 0 &&
            Array.IndexOf(damageSources, entity.PanicCause ?? string.Empty) < 0) return false;
        state.Speed = Math.Clamp(movement.EffectiveMovementSpeed * speed, 0, 0.3f);
        return state.Speed > 0 && SelectRoute(entity, dimension, ref state, tick);
    }

    bool SelectRoute(Entity entity, Dimension dimension, ref EntityGoalState state, ulong tick) {
        state.PathTick = tick + 10;
        int x = (int)MathF.Floor(entity.Position.X);
        int y = (int)MathF.Floor(entity.Position.Y);
        int z = (int)MathF.Floor(entity.Position.Z);

        uint random = state.RandomState == 0 ? 0xA341316Cu : state.RandomState;
        random ^= random << 13;
        random ^= random >> 17;
        random ^= random << 5;
        state.RandomState = random;

        float heading = (random >> 8) * (MathF.Tau / 16777216f);
        int distance = 3 + (int)(random & 3);

        (float directionZ, float directionX) = MathF.SinCos(heading);

        float preferredX = directionX * distance;
        float preferredZ = directionZ * distance;
        float best = float.NegativeInfinity;
        for (int stepX = -6; stepX <= 6; stepX++) {
            for (int stepZ = -6; stepZ <= 6; stepZ++) {
                int distanceSquared = stepX * stepX + stepZ * stepZ;
                if (distanceSquared is < 4 or > 36) continue;

                float offsetX = stepX - preferredX;
                float offsetZ = stepZ - preferredZ;
                float score = -(offsetX * offsetX + offsetZ * offsetZ);
                if (score + (preferWater ? 3 : 0) <= best) continue;

                int nextX = x + stepX;
                int nextZ = z + stepZ;
                int destinationY = y;
                if (!RandomStrollGoal.SafePosition(dimension, nextX, destinationY, nextZ, entity.CollisionWidth, entity.GetCollisionHeight())) {
                    destinationY++;
                    if (!RandomStrollGoal.SafePosition(dimension, nextX, destinationY, nextZ, entity.CollisionWidth, entity.GetCollisionHeight()))
                        continue;
                }
                if (preferWater) {
                    foreach ((int waterX, int waterZ) in WaterOffsets) {
                        string block = dimension.GetPermutation(nextX + waterX, destinationY - 1, nextZ + waterZ).Identifier;
                        if (block is "minecraft:water" or "minecraft:flowing_water") { score += 3; break; }
                    }
                }
                if (score <= best) continue;
                best = score;
                state.DestinationX = nextX + 0.5f;
                state.DestinationY = destinationY;
                state.DestinationZ = nextZ + 0.5f;
            }
        }
        if (float.IsNegativeInfinity(best)) return false;

        EntityPathfinder.FindPath(entity, dimension, state.DestinationX, state.DestinationY, state.DestinationZ, 0.16f, ref state);
        return state.DirectPath || state.PathLength > 0;
    }

    public override bool CanContinue(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        if (tick >= entity.PanicUntil || tick < movement.KnockbackUntilTick) return false;
        if (movement.Grounded && movement.HorizontalCollision && tick >= state.PathTick)
            return SelectRoute(entity, dimension, ref state, tick);

        if (!state.DirectPath) return state.PathIndex < state.PathLength;
        float dx = state.DestinationX - entity.Position.X;
        float dz = state.DestinationZ - entity.Position.Z;
        return dx * dx + dz * dz > 0.16f;
    }

    public override void Tick(Entity entity, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        using ProfilerZone profile = Profiler.Zone("Panic.Tick");
        EntityPathfinder.FollowRoute(entity, movement, ref state);
    }
}
