using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;

namespace BasaltBE.Basalt.Entities.AI.Goals;

internal sealed class LookAtPlayerGoal(
    int priority,
    int order,
    float distance,
    float viewAngle,
    float probability,
    int minimumDuration,
    int maximumDuration
) : EntityGoal(priority, order) {
    private const int RetryDelay = 40;

    public override EntityGoalControl Controls => EntityGoalControl.Look;

    public override bool CanStart(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        if (tick < state.NextDecisionTick) return false;
        if (FindPlayer(entity, dimension) is not { } player || !InView(entity, player)) return false;
        if (NextRandom(ref state) > probability) return false;
        state.NextDecisionTick = tick + (ulong)(minimumDuration + NextRandom(ref state) * (maximumDuration - minimumDuration + 1));
        return true;
    }

    public override bool CanContinue(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) =>
        tick < state.NextDecisionTick && FindPlayer(entity, dimension) is { } player && InView(entity, player);

    public override void Tick(Entity entity, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        using ProfilerZone profile = Profiler.Zone("LookAtPlayer.Tick");
        if (entity.SpawnedDimension is not { } dimension || FindPlayer(entity, dimension) is not { } player) return;
        float dx = player.Position.X - entity.Position.X;
        float dz = player.Position.Z - entity.Position.Z;
        entity.HeadRotation = MathF.Atan2(-dx, dz) * (180 / MathF.PI);
    }

    public override void Stop(Entity entity, ref EntityGoalState state, ulong tick) {
        entity.HeadRotation = entity.Rotation.Y;
        state.NextDecisionTick = tick + RetryDelay + (ulong)(NextRandom(ref state) * RetryDelay);
    }

    Player? FindPlayer(Entity entity, Dimension dimension) {
        Player? nearest = null;
        float range = distance * distance;
        foreach (Player player in dimension.GetPlayers()) {
            if (!player.Spawned || player.Disposed || player.Dead || player.SpawnedDimension != dimension) continue;
            float dx = player.Position.X - entity.Position.X;
            float dz = player.Position.Z - entity.Position.Z;
            float candidateRange = dx * dx + dz * dz;
            if (candidateRange >= range) continue;
            range = candidateRange;
            nearest = player;
        }
        return nearest;
    }

    bool InView(Entity entity, Player player) {
        if (viewAngle >= 360) return true;
        float dx = player.Position.X - entity.Position.X;
        float dz = player.Position.Z - entity.Position.Z;
        float targetYaw = MathF.Atan2(-dx, dz) * (180 / MathF.PI);
        float difference = MathF.Abs((targetYaw - entity.Rotation.Y + 540) % 360 - 180);
        return difference <= viewAngle * 0.5f;
    }

    static float NextRandom(ref EntityGoalState state) {
        uint value = state.RandomState;
        value ^= value << 13;
        value ^= value >> 17;
        value ^= value << 5;
        state.RandomState = value;
        return (value >> 8) * (1f / 16777216f);
    }
}
