using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types.Components;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.AI.Goals;

internal sealed class ChasePlayerGoal(
    int priority,
    int order,
    EntityTypeFilter[]? targets,
    float attackDamage,
    string[]? temptingItems = null,
    float detectionRange = 12,
    float speedMultiplier = 1.8f,
    bool flee = false,
    float fleeDistance = 8,
    bool mustSee = false,
    ulong mustSeeForgetDuration = 0,
    ulong persistDuration = 0,
    float targetSearchHeight = float.MaxValue,
    ulong attackInterval = 20,
    ulong scanInterval = 4,
    bool reselectTargets = true
) : EntityGoal(priority, order) {
    private const float StopRangeSquared = 2.25f;
    private const float Speed = 0.15f;
    private const float FleeSpeed = 0.35f;
    private const float PanicRange = 16;

    public override EntityGoalControl Controls => EntityGoalControl.Move | EntityGoalControl.Jump;

    public override bool CanStart(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        Entity? target = FindTarget(entity, dimension, ref state, tick);
        if (target is null) return false;
        float targetDx = target.Position.X - entity.Position.X;
        float targetDz = target.Position.Z - entity.Position.Z;
        if (flee && targetDx * targetDx + targetDz * targetDz >= detectionRange * detectionRange) return false;
        state.DestinationX = target.Position.X;
        state.DestinationY = target.Position.Y;
        if (flee) SetFleeDestination(entity, target, ref state);
        else state.DestinationZ = target.Position.Z;
        state.Speed = Math.Clamp(movement.MovementSpeed * speedMultiplier, 0, flee ? FleeSpeed : Speed);
        return state.Speed > 0;
    }

    public override bool CanContinue(Entity entity, Dimension dimension, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        Entity? target = FindTarget(entity, dimension, ref state, tick);
        if (target is null) return false;

        float dx = target.Position.X - entity.Position.X;
        float dz = target.Position.Z - entity.Position.Z;
        float targetDistance = dx * dx + dz * dz;
        if (flee) {
            if (targetDistance >= PanicRange * PanicRange) return false;
            float destinationDistance = DistanceSquared(
                entity.Position.X, entity.Position.Z, state.DestinationX, state.DestinationZ
            );
            if (destinationDistance < 2.25f) SetFleeDestination(entity, target, ref state);
        } else if (targetDistance <= StopRangeSquared && MathF.Abs(target.Position.Y - entity.Position.Y) < 1.8f) return true;
        else {
            state.DestinationX = target.Position.X;
            state.DestinationY = target.Position.Y;
        }
        if (!flee) state.DestinationZ = target.Position.Z;
        state.Speed = Math.Clamp(movement.MovementSpeed * speedMultiplier, 0, flee ? FleeSpeed : Speed);
        return state.Speed > 0;
    }

    public override void Tick(Entity entity, EntityMovementTrait movement, ref EntityGoalState state, ulong tick) {
        using ProfilerZone profile = Profiler.Zone("ChasePlayer.Tick");
        Entity? target = entity.SpawnedDimension is { } currentDimension
            ? FindTarget(entity, currentDimension, ref state, tick)
            : null;
        if (target is null) return;
        float targetDx = target.Position.X - entity.Position.X;
        float targetDz = target.Position.Z - entity.Position.Z;
        float targetDistance = targetDx * targetDx + targetDz * targetDz;
        if (!flee && targetDistance <= StopRangeSquared && MathF.Abs(target.Position.Y - entity.Position.Y) < 1.8f) {
            if (attackDamage > 0 && tick >= state.NextDecisionTick && target.GetTrait<EntityHealthTrait>() is { } health) {
                health.ApplyDamage(attackDamage, EntityDamageCause.Entity, entity);
                state.NextDecisionTick = tick + attackInterval;
            }
            return;
        }

        if (movement.HorizontalCollision || tick >= state.PathTick + 10 || !state.DirectPath &&
            (state.Path is null || state.PathLength > 0 && state.PathIndex >= state.PathLength)) {
            EntityPathfinder.FindPath(entity, entity.SpawnedDimension!, state.DestinationX, state.DestinationY, state.DestinationZ, StopRangeSquared, ref state);
            state.PathIndex = 0;
            state.PathTick = tick;
        }

        if (state.DirectPath) {
            float moveX = flee ? state.DestinationX - entity.Position.X : targetDx;
            float moveZ = flee ? state.DestinationZ - entity.Position.Z : targetDz;
            if (flee && moveX * moveX + moveZ * moveZ < 0.0001f) { moveX = 1; moveZ = 0; }
            float scale = state.Speed / MathF.Sqrt(moveX * moveX + moveZ * moveZ);
            movement.AiMotionX = moveX * scale;
            movement.AiMotionZ = moveZ * scale;
            entity.Rotation.Y = MathF.Atan2(-moveX, moveZ) * (180 / MathF.PI);
            entity.HeadRotation = entity.Rotation.Y;
            return;
        }

        int x = (int)MathF.Floor(entity.Position.X);
        int y = (int)MathF.Floor(entity.Position.Y);
        int z = (int)MathF.Floor(entity.Position.Z);
        while (state.Path is { } path && state.PathIndex < state.PathLength &&
               DistanceSquared(entity.Position.X, entity.Position.Z, path[state.PathIndex].X + 0.5f, path[state.PathIndex].Z + 0.5f) < 0.16f)
            state.PathIndex++;
        (int X, int Y, int Z) next = state.Path is { } route && state.PathIndex < state.PathLength ? route[state.PathIndex] : (x, y, z);
        int bestX = next.X;
        int bestY = next.Y;
        int bestZ = next.Z;

        float dx = bestX + 0.5f - entity.Position.X;
        float dz = bestZ + 0.5f - entity.Position.Z;
        float lengthSquared = dx * dx + dz * dz;
        if (lengthSquared > 0.04f) {
            float scale = state.Speed / MathF.Sqrt(lengthSquared);
            movement.AiMotionX = dx * scale;
            movement.AiMotionZ = dz * scale;
            entity.Rotation.Y = MathF.Atan2(-dx, dz) * (180 / MathF.PI);
            entity.HeadRotation = entity.Rotation.Y;
        }
        if ((bestY > y || bestX == x && bestZ == z && movement.HorizontalCollision) && movement.Grounded)
            movement.AiJump = true;
    }

    void SetFleeDestination(Entity entity, Entity target, ref EntityGoalState state) {
        float dx = entity.Position.X - target.Position.X;
        float dz = entity.Position.Z - target.Position.Z;
        float length = MathF.Sqrt(dx * dx + dz * dz);
        if (length < 0.01f) { dx = 1; dz = 0; length = 1; }
        state.DestinationX = entity.Position.X + dx / length * fleeDistance;
        state.DestinationY = entity.Position.Y;
        state.DestinationZ = entity.Position.Z + dz / length * fleeDistance;
    }

    Entity? FindTarget(Entity entity, Dimension dimension, ref EntityGoalState state, ulong tick) {
        using ProfilerZone profile = Profiler.Zone("ChasePlayer.FindTarget");
        if (state.Target is { } cached) {
            if (cached.Dead || cached.SpawnedDimension != dimension) {
                state.Target = null;
                state.TargetLostSightTick = null;
                state.TargetInvalidTick = null;
            } else {
                bool inRange = IsTargetInRange(entity, cached);
                bool visible = inRange && (!RequiresSight(cached) || CanSee(entity, cached, dimension));
                if (visible) {
                    state.TargetLostSightTick = null;
                    state.TargetInvalidTick = null;
                    if (tick < state.NextTargetScanTick || !reselectTargets) {
                        state.NextTargetScanTick = tick + scanInterval;
                        return cached;
                    }
                } else {
                    if (inRange && RequiresSight(cached)) state.TargetLostSightTick ??= tick;
                    else state.TargetLostSightTick = null;
                    state.TargetInvalidTick ??= tick;

                    bool sightGrace = state.TargetLostSightTick is ulong lostSight && tick - lostSight < mustSeeForgetDuration;
                    bool persist = state.TargetInvalidTick is ulong invalid && tick - invalid < persistDuration;
                    if (sightGrace || persist) return cached;

                    state.Target = null;
                    state.TargetLostSightTick = null;
                    state.TargetInvalidTick = null;
                }
            }
        }
        state.NextTargetScanTick = tick + scanInterval;
        Entity? target = null;
        float rangeSquared = detectionRange * detectionRange;
        float nearest = rangeSquared;
        foreach (Player player in dimension.GetPlayers()) {
            if (!player.Spawned || player.Disposed || player.Dead || player.SpawnedDimension != dimension || !MatchesTarget(player) ||
                MathF.Abs(player.Position.Y - entity.Position.Y) > targetSearchHeight ||
                RequiresSight(player) && !CanSee(entity, player, dimension)) continue;
            float distance = DistanceSquared(entity.Position.X, entity.Position.Z, player.Position.X, player.Position.Z);
            if (distance > TargetRangeSquared(player)) continue;
            if (distance < nearest) { nearest = distance; target = player; }
        }

        int cellX = (int)MathF.Floor(entity.Position.X) >> 3;
        int cellZ = (int)MathF.Floor(entity.Position.Z) >> 3;
        int cellRange = (int)MathF.Ceiling(MathF.Sqrt(rangeSquared) / 8);
        for (int x = cellX - cellRange; x <= cellX + cellRange; x++) {
            for (int z = cellZ - cellRange; z <= cellZ + cellRange; z++) {
                foreach (Entity candidate in dimension.EntityIndex.GetCellEntities(x, z)) {
                    if (candidate == entity || candidate is Player || candidate.Dead || candidate.SpawnedDimension != dimension ||
                        !MatchesTarget(candidate) || MathF.Abs(candidate.Position.Y - entity.Position.Y) > targetSearchHeight ||
                        RequiresSight(candidate) && !CanSee(entity, candidate, dimension)) continue;
                    float distance = DistanceSquared(entity.Position.X, entity.Position.Z, candidate.Position.X, candidate.Position.Z);
                    if (distance > TargetRangeSquared(candidate)) continue;
                    if (distance < nearest) { nearest = distance; target = candidate; }
                }
            }
        }
        state.Target = target;
        state.TargetLostSightTick = null;
        state.TargetInvalidTick = null;
        return target;
    }

    bool IsTargetInRange(Entity entity, Entity target) {
        if (!MatchesTarget(target) || MathF.Abs(target.Position.Y - entity.Position.Y) > targetSearchHeight) return false;
        float range = TargetRangeSquared(target);
        if (flee) range = Math.Max(range, PanicRange * PanicRange);
        return DistanceSquared(entity.Position.X, entity.Position.Z, target.Position.X, target.Position.Z) <= range;
    }

    static bool CanSee(Entity entity, Entity target, Dimension dimension) {
        Vec3 origin = entity.GetHeadPosition();
        Vec3 destination = target.GetHeadPosition();
        Vec3 direction = new() {
            X = destination.X - origin.X,
            Y = destination.Y - origin.Y,
            Z = destination.Z - origin.Z
        };
        float distance = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (distance <= 0.01f) return true;
        return dimension.Raycast(origin, direction, distance, new RaycastOptions { Entities = false }) is null;
    }

    bool MatchesTarget(Entity candidate) {
        if (candidate is Player { GameType: GameType.Creative or GameType.Spectator }) return false;
        if (temptingItems is { Length: > 0 }) {
            if (candidate is not Player player || player.GetTrait<PlayerInventoryTrait>() is not { } inventory ||
                inventory.Inventory.GetItem(inventory.SelectedSlot) is not { } held ||
                Array.IndexOf(temptingItems, held.Type.Identifier) < 0) return false;
            if (targets is null || targets.Length == 0) return true;
        }
        if (targets is null || targets.Length == 0) return candidate is Player;
        foreach (EntityTypeFilter target in targets) {
            if (target.Filters is null || MatchFilter(candidate, target.Filters)) return true;
        }
        return false;
    }

    bool RequiresSight(Entity candidate) {
        if (mustSee) return true;
        if (targets is null) return false;
        foreach (EntityTypeFilter target in targets)
            if (target.MustSee == true && (target.Filters is null || MatchFilter(candidate, target.Filters))) return true;
        return false;
    }

    float TargetRangeSquared(Entity candidate) {
        if (flee) return detectionRange * detectionRange;
        if (targets is null || targets.Length == 0) return detectionRange * detectionRange;
        float range = 0;
        foreach (EntityTypeFilter target in targets) {
            if (target.Filters is not null && !MatchFilter(candidate, target.Filters)) continue;
            double distance = target.MaxDistance is double configured && double.IsFinite(configured) && configured > 0
                ? Math.Min(configured, detectionRange)
                : detectionRange;
            range = Math.Max(range, (float)(distance * distance));
        }
        return range;
    }

    static bool MatchFilter(Entity candidate, EntityFilter filter) {
        if (filter.And is { } and && !MatchAll(candidate, and)) return false;
        if (filter.AllOf is { } all && !MatchAll(candidate, all)) return false;
        if (filter.Or is { } or && !MatchAny(candidate, or)) return false;
        if (filter.AnyOf is { } any && !MatchAny(candidate, any)) return false;
        if (filter.Test is null) return filter.And is not null || filter.AllOf is not null || filter.Or is not null || filter.AnyOf is not null;
        string? value = filter.Value?.Text;
        bool result = filter.Test switch {
            "is_family" => value is not null && candidate.Type is { } type && Array.IndexOf(type.Families, value) >= 0,
            "is_type" => value is not null && candidate.Type?.Identifier == value,
            "is_player" => candidate is Player,
            "has_component" => value is not null && HasComponent(candidate, value),
            "is_owner" => false,
            _ => false
        };
        bool negate = filter.Operator is { Number: 1 } || filter.Operator?.Text is "not" or "!=";
        return negate ? !result : result;
    }

    static bool MatchAll(Entity candidate, EntityFilter[] filters) {
        foreach (EntityFilter filter in filters)
            if (!MatchFilter(candidate, filter)) return false;

        return true;
    }

    static bool MatchAny(Entity candidate, EntityFilter[] filters) {
        foreach (EntityFilter filter in filters)
            if (MatchFilter(candidate, filter)) return true;

        return false;
    }

    static bool HasComponent(Entity entity, string component) => component switch {
        "minecraft:is_tamed" => entity.Flags.Get(ActorFlag.Tamed),
        "minecraft:is_baby" => entity.Flags.Get(ActorFlag.Baby),
        _ => entity.Type is { } type && Array.IndexOf(type.Components, component) >= 0
    };

    static float DistanceSquared(float x, float z, float targetX, float targetZ) {
        float dx = targetX - x;
        float dz = targetZ - z;
        return dx * dx + dz * dz;
    }

}
