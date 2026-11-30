using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace BasaltBE.Basalt.Entities.AI;

internal static class EntityPathfinder {
    private const int SearchRadius = 16;
    private const int SearchLimit = 512;
    private const int MaximumSmoothingDistance = 8;
    private const float TurnCost = 0.15f;
    private static readonly (int X, int Z)[] Steps = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];
    private static readonly int[] StepHeights = [0, 1, -1];

    [ThreadStatic]
    private static SearchWorkspace? currentSearch;

    internal static void FollowRoute(Entity entity, EntityMovementTrait movement, ref EntityGoalState state) {
        if (state.DirectPath) {
            float directX = state.DirectPathX - entity.Position.X;
            float directZ = state.DirectPathZ - entity.Position.Z;
            float distanceSquared = directX * directX + directZ * directZ;
            if (distanceSquared > 0.0001f) {
                float directScale = Math.Min(1, state.Speed / MathF.Sqrt(distanceSquared));
                movement.AiMotionX = directX * directScale;
                movement.AiMotionZ = directZ * directScale;
                movement.FaceAiMovement();
            }
            return;
        }

        while (state.Path is { } path && state.PathIndex < state.PathLength) {
            (int X, int Y, int Z) next = path[state.PathIndex];
            float offsetX = next.X + 0.5f - entity.Position.X;
            float offsetZ = next.Z + 0.5f - entity.Position.Z;
            float distanceSquared = offsetX * offsetX + offsetZ * offsetZ;
            if (distanceSquared >= 0.16f || MathF.Abs(next.Y - entity.Position.Y) >= 0.5f) break;
            state.PathIndex++;
        }
        if (state.Path is not { } route || state.PathIndex >= state.PathLength) return;

        (int X, int Y, int Z) waypoint = route[state.PathIndex];
        float dx = waypoint.X + 0.5f - entity.Position.X;
        float dz = waypoint.Z + 0.5f - entity.Position.Z;
        float lengthSquared = dx * dx + dz * dz;
        if (waypoint.Y > entity.Position.Y + 0.25f && movement.Grounded) movement.AiJump = true;
        if (lengthSquared <= 0.0001f) return;

        float scale = Math.Min(1, state.Speed / MathF.Sqrt(lengthSquared));
        movement.AiMotionX = dx * scale;
        movement.AiMotionZ = dz * scale;
        movement.FaceAiMovement();
    }

    public static void FindPath(
        Entity entity,
        Dimension dimension,
        float targetX,
        float targetY,
        float targetZ,
        float stopDistanceSquared,
        ref EntityGoalState state,
        bool allowDirect = true
    ) {
        using ProfilerZone profile = Profiler.Zone("EntityPathfinder.FindPath");
        state.PathIndex = 0;
        state.PathLength = 0;
        state.DirectPath = false;
        if (!float.IsFinite(targetX) || !float.IsFinite(targetY) || !float.IsFinite(targetZ) ||
            !float.IsFinite(entity.Position.X) || !float.IsFinite(entity.Position.Y) || !float.IsFinite(entity.Position.Z))
            return;

        SearchWorkspace search = currentSearch ??= new SearchWorkspace();
        search.Clear();

        (int X, int Y, int Z) start = ((int)MathF.Floor(entity.Position.X), (int)MathF.Floor(entity.Position.Y), (int)MathF.Floor(entity.Position.Z));
        if (allowDirect && MathF.Abs(targetY - start.Y) < 0.5f &&
            MathF.Abs(targetX - (start.X + 0.5f)) <= SearchRadius &&
            MathF.Abs(targetZ - (start.Z + 0.5f)) <= SearchRadius) {
            if (ClearSameLevelRoute(search, dimension, entity, start.Y,
                entity.Position.X, entity.Position.Z, targetX, targetZ)) {
                state.DirectPath = true;
                state.DirectPathX = targetX;
                state.DirectPathZ = targetZ;
                return;
            }
        }

        search.Open.Enqueue(start, 0);
        search.Costs[start] = 0;
        (int X, int Y, int Z) closest = start;
        float closestDistance = DistanceSquared(start.X + 0.5f, start.Y, start.Z + 0.5f, targetX, targetY, targetZ);
        int expanded = 0;
        while (expanded < SearchLimit && search.Open.TryDequeue(out var current, out _)) {
            if (!search.Visited.Add(current)) continue;
            expanded++;
            float currentDistance = DistanceSquared(current.X + 0.5f, current.Y, current.Z + 0.5f, targetX, targetY, targetZ);
            if (currentDistance < closestDistance) { closest = current; closestDistance = currentDistance; }
            if (currentDistance <= stopDistanceSquared && current != start) { closest = current; break; }
            float currentCost = search.Costs[current];
            bool hasParent = search.Previous.TryGetValue(current, out var parent);
            foreach ((int stepX, int stepZ) in Steps) {
                bool diagonal = stepX != 0 && stepZ != 0;
                float turn = hasParent && (current.X - parent.X != stepX || current.Z - parent.Z != stepZ) ? TurnCost : 0;
                int nextX = current.X + stepX;
                int nextZ = current.Z + stepZ;
                if (Math.Abs(nextX - start.X) > SearchRadius || Math.Abs(nextZ - start.Z) > SearchRadius) continue;
                if (diagonal &&
                    ((!SafePosition(search, dimension, entity, nextX, current.Y, current.Z) &&
                      !SafePosition(search, dimension, entity, nextX, current.Y - 1, current.Z)) ||
                     (!SafePosition(search, dimension, entity, current.X, current.Y, nextZ) &&
                      !SafePosition(search, dimension, entity, current.X, current.Y - 1, nextZ))))
                    continue;

                foreach (int stepY in StepHeights) {
                    int nextY = current.Y + stepY;
                    var next = (nextX, nextY, nextZ);
                    if (search.Visited.Contains(next) || !SafePosition(search, dimension, entity, nextX, nextY, nextZ)) continue;
                    if (diagonal &&
                        (!SafePosition(search, dimension, entity, current.X + stepX, nextY, current.Z) ||
                         !SafePosition(search, dimension, entity, current.X, nextY, current.Z + stepZ)))
                        continue;
                    float cost = currentCost + (diagonal ? 1.4142f : 1) +
                        Math.Abs(nextY - current.Y) * 0.5f + turn;
                    ref float oldCost = ref CollectionsMarshal.GetValueRefOrAddDefault(search.Costs, next, out bool known);
                    if (known && oldCost <= cost) break;
                    oldCost = cost;
                    search.Previous[next] = current;
                    search.Open.Enqueue(next, cost + MathF.Sqrt(DistanceSquared(nextX + 0.5f, nextY, nextZ + 0.5f, targetX, targetY, targetZ)));
                    break;
                }
            }
        }

        if (closest == start) return;

        List<(int X, int Y, int Z)> route = search.Route;
        while (closest != start && search.Previous.TryGetValue(closest, out var parent)) { route.Add(closest); closest = parent; }
        route.Reverse();
        if (route.Count == 0) return;

        for (int anchor = 0; anchor < route.Count - 2; anchor++) {
            (int X, int Y, int Z) from = route[anchor];
            int shortcut = anchor;
            int lastCandidate = Math.Min(route.Count - 1, anchor + MaximumSmoothingDistance);
            for (int candidate = lastCandidate; candidate > anchor; candidate--) {
                (int X, int Y, int Z) to = route[candidate];
                if (to.Y != from.Y || !ClearSameLevelRoute(search, dimension, entity, from.Y,
                    from.X + 0.5f, from.Z + 0.5f, to.X + 0.5f, to.Z + 0.5f)) continue;
                shortcut = candidate;
                break;
            }
            if (shortcut > anchor + 1) route.RemoveRange(anchor + 1, shortcut - anchor - 1);
        }

        if (state.Path is null || state.Path.Length < route.Count)
            Array.Resize(ref state.Path, Math.Max(route.Count, state.Path?.Length * 2 ?? 16));
        route.CopyTo(state.Path);
        state.PathLength = route.Count;
    }

    static float DistanceSquared(float x, float y, float z, float targetX, float targetY, float targetZ) {
        float dx = targetX - x;
        float dy = targetY - y;
        float dz = targetZ - z;
        return dx * dx + dy * dy + dz * dz;
    }

    static bool SafePosition(SearchWorkspace search, Dimension dimension, Entity entity, int x, int y, int z) {
        var position = (x, y, z);
        if (search.SafePositions.TryGetValue(position, out bool safe)) return safe;
        safe = RandomStrollGoal.SafePosition(dimension, x, y, z, entity.CollisionWidth, entity.GetCollisionHeight());
        search.SafePositions.Add(position, safe);
        return safe;
    }

    static bool ClearSameLevelRoute(
        SearchWorkspace search,
        Dimension dimension,
        Entity entity,
        int y,
        float fromX,
        float fromZ,
        float toX,
        float toZ
    ) {
        float dx = toX - fromX;
        float dz = toZ - fromZ;
        int samples = Math.Max(1, (int)MathF.Ceiling(MathF.Max(MathF.Abs(dx), MathF.Abs(dz)) * 4));
        int previousX = (int)MathF.Floor(fromX);
        int previousZ = (int)MathF.Floor(fromZ);
        for (int sample = 1; sample <= samples; sample++) {
            float progress = (float)sample / samples;
            int x = (int)MathF.Floor(fromX + dx * progress);
            int z = (int)MathF.Floor(fromZ + dz * progress);
            if (sample > 1 && x == previousX && z == previousZ) continue;
            if (!SafePosition(search, dimension, entity, x, y, z)) return false;
            if (x != previousX && z != previousZ &&
                (!SafePosition(search, dimension, entity, x, y, previousZ) ||
                 !SafePosition(search, dimension, entity, previousX, y, z))) return false;
            previousX = x;
            previousZ = z;
        }
        return true;
    }

    sealed class SearchWorkspace {
        public readonly PriorityQueue<(int X, int Y, int Z), float> Open = new();
        public readonly Dictionary<(int X, int Y, int Z), (int X, int Y, int Z)> Previous = [];
        public readonly Dictionary<(int X, int Y, int Z), float> Costs = [];
        public readonly HashSet<(int X, int Y, int Z)> Visited = [];
        public readonly Dictionary<(int X, int Y, int Z), bool> SafePositions = [];
        public readonly List<(int X, int Y, int Z)> Route = [];

        public void Clear() {
            Open.Clear();
            Previous.Clear();
            Costs.Clear();
            Visited.Clear();
            SafePositions.Clear();
            Route.Clear();
        }
    }
}
