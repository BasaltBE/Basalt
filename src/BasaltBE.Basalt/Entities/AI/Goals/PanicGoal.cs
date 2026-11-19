using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.AI.Goals;

internal sealed class PanicGoal(int priority, int order, float speed, string[]? damageSources, bool preferWater) : EntityGoal(priority, order) {
    private static readonly (int X, int Z)[] WaterOffsets = [(0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)];
    public override EntityGoalControl Controls => EntityGoalControl.Move | EntityGoalControl.Jump;

    public override bool CanStart(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        if (tick >= entity.PanicUntil || !movement.Grounded ||
            damageSources is { Length: > 0 } && !damageSources.Contains("all", StringComparer.Ordinal) &&
            !damageSources.Contains(entity.PanicCause ?? string.Empty, StringComparer.Ordinal)) return false;
        state.Speed = Math.Clamp(movement.MovementSpeed * speed, 0, 0.3f);
        return state.Speed > 0 && SelectDestination(entity, dimension, ref state);
    }

    bool SelectDestination(Entity entity, Dimension dimension, ref EntityGoalState state) {
        int x = (int)MathF.Floor(entity.Position.X);
        int y = (int)MathF.Floor(entity.Position.Y);
        int z = (int)MathF.Floor(entity.Position.Z);
        float awayX = entity.Position.X - entity.PanicFromX;
        float awayZ = entity.Position.Z - entity.PanicFromZ;
        float length = MathF.Sqrt(awayX * awayX + awayZ * awayZ);
        if (length < 0.01f) { awayX = 1; awayZ = 0; length = 1; }
        awayX /= length;
        awayZ /= length;
        float best = -1;
        for (int stepX = -6; stepX <= 6; stepX++) {
            for (int stepZ = -6; stepZ <= 6; stepZ++) {
                if (stepX == 0 && stepZ == 0) continue;
                int nextX = x + stepX;
                int nextZ = z + stepZ;
                if (!RandomStrollGoal.SafePosition(dimension, nextX, y, nextZ, entity.CollisionWidth, entity.GetCollisionHeight())) continue;
                float score = stepX * awayX + stepZ * awayZ;
                if (preferWater) {
                    foreach ((int offsetX, int offsetZ) in WaterOffsets) {
                        string block = dimension.GetPermutation(nextX + offsetX, y - 1, nextZ + offsetZ).Identifier;
                        if (block is "minecraft:water" or "minecraft:flowing_water") { score += 3; break; }
                    }
                }
                if (score <= best) continue;
                best = score;
                state.DestinationX = nextX + 0.5f;
                state.DestinationZ = nextZ + 0.5f;
            }
        }
        return best > 0;
    }

    public override bool CanContinue(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        if (tick >= entity.PanicUntil) return false;
        if (movement.Grounded && movement.HorizontalCollision && SelectDestination(entity, dimension, ref state)) return true;
        float dx = state.DestinationX - entity.Position.X;
        float dz = state.DestinationZ - entity.Position.Z;
        return dx * dx + dz * dz > 0.16f;
    }

    public override void Tick(Entity entity, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        using ProfilerZone profile = Profiler.Zone("Panic.Tick");
        float dx = state.DestinationX - entity.Position.X;
        float dz = state.DestinationZ - entity.Position.Z;
        float distanceSquared = dx * dx + dz * dz;
        if (distanceSquared <= 0.16f) return;
        float scale = state.Speed / MathF.Sqrt(distanceSquared);
        movement.AiMotionX = dx * scale;
        movement.AiMotionZ = dz * scale;
        if (movement.Grounded && movement.HorizontalCollision) movement.AiJump = true;
        entity.Rotation.Y = MathF.Atan2(-dx, dz) * (180 / MathF.PI);
        entity.HeadRotation = entity.Rotation.Y;
    }
}
