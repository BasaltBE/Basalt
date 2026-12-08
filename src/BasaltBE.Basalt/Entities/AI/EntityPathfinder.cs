using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Entities.AI.Goals;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace BasaltBE.Basalt.Entities.AI;

internal static class EntityPathfinder {
    private const int SearchRadius = 16;
    private const int GridSize = SearchRadius * 2 + 1;
    private const int GridPlane = GridSize * GridSize;
    private const int CellCount = GridSize * GridSize * GridSize;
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

        int startX = (int)MathF.Floor(entity.Position.X);
        int startY = (int)MathF.Floor(entity.Position.Y);
        int startZ = (int)MathF.Floor(entity.Position.Z);
        float width = entity.CollisionWidth;
        float height = entity.GetCollisionHeight();

        SearchWorkspace search = currentSearch ??= new SearchWorkspace();
        search.Begin(startX, startY, startZ, width, height);

        if (allowDirect && MathF.Abs(targetY - startY) < 0.5f &&
            MathF.Abs(targetX - (startX + 0.5f)) <= SearchRadius &&
            MathF.Abs(targetZ - (startZ + 0.5f)) <= SearchRadius) {
            if (ClearSameLevelRoute(search, dimension, startY,
                entity.Position.X, entity.Position.Z, targetX, targetZ)) {
                state.DirectPath = true;
                state.DirectPathX = targetX;
                state.DirectPathZ = targetZ;
                return;
            }
        }

        if (dimension.PathfindBudgetDeadline != 0 && Stopwatch.GetTimestamp() >= dimension.PathfindBudgetDeadline)
            return;

        int startIndex = search.GetNodeIndex(startX, startY, startZ);
        search.Open.Enqueue(startIndex, 0);
        search.SetStart(startIndex);
        int closestIndex = startIndex;
        float closestDistance = DistanceSquared(startX + 0.5f, startY, startZ + 0.5f, targetX, targetY, targetZ);
        int expanded = 0;
        while (expanded < SearchLimit && search.Open.TryDequeue(out int currentIndex, out _)) {
            if (!search.TryMarkVisited(currentIndex)) continue;
            expanded++;
            search.DecodeNode(currentIndex, out int currentX, out int currentY, out int currentZ);
            float currentDistance = DistanceSquared(currentX + 0.5f, currentY, currentZ + 0.5f, targetX, targetY, targetZ);
            if (currentDistance < closestDistance) { closestIndex = currentIndex; closestDistance = currentDistance; }
            if (currentDistance <= stopDistanceSquared && currentIndex != startIndex) { closestIndex = currentIndex; break; }

            float currentCost = search.GetCost(currentIndex);
            int parentIndex = search.GetParent(currentIndex);
            bool hasParent = parentIndex >= 0;

            int parentX = 0;
            int parentZ = 0;
            if (hasParent) search.DecodeNode(parentIndex, out parentX, out _, out parentZ);

            for (int stepIndex = 0; stepIndex < Steps.Length; stepIndex++) {
                (int stepX, int stepZ) = Steps[stepIndex];
                bool diagonal = stepX != 0 && stepZ != 0;
                float turn = hasParent && (currentX - parentX != stepX || currentZ - parentZ != stepZ) ? TurnCost : 0;
                int nextX = currentX + stepX;
                int nextZ = currentZ + stepZ;
                if (Math.Abs(nextX - startX) > SearchRadius || Math.Abs(nextZ - startZ) > SearchRadius) continue;
                if (diagonal &&
                    ((!SafePosition(search, dimension, nextX, currentY, currentZ) &&
                      !SafePosition(search, dimension, nextX, currentY - 1, currentZ)) ||
                     (!SafePosition(search, dimension, currentX, currentY, nextZ) &&
                      !SafePosition(search, dimension, currentX, currentY - 1, nextZ))))
                    continue;

                for (int heightIndex = 0; heightIndex < StepHeights.Length; heightIndex++) {
                    int stepY = StepHeights[heightIndex];
                    int nextY = currentY + stepY;
                    int nextIndex = search.GetNodeIndex(nextX, nextY, nextZ);
                    if (search.IsVisited(nextIndex) || !SafePosition(search, dimension, nextX, nextY, nextZ, nextIndex)) continue;
                    if (diagonal &&
                        (!SafePosition(search, dimension, nextX, nextY, currentZ) ||
                         !SafePosition(search, dimension, currentX, nextY, nextZ)))
                        continue;
                    float cost = currentCost + (diagonal ? 1.4142f : 1) +
                        Math.Abs(stepY) * 0.5f + turn;
                    if (!search.TryImproveCost(nextIndex, cost, currentIndex)) break;
                    search.Open.Enqueue(nextIndex, cost + MathF.Sqrt(DistanceSquared(nextX + 0.5f, nextY, nextZ + 0.5f, targetX, targetY, targetZ)));
                    break;
                }
            }
        }

        if (closestIndex == startIndex) return;

        List<(int X, int Y, int Z)> route = search.Route;
        int walk = closestIndex;
        while (walk != startIndex && walk >= 0) {
            int parent = search.GetParent(walk);
            if (parent < 0) break;
            search.DecodeNode(walk, out int wx, out int wy, out int wz);
            route.Add((wx, wy, wz));
            walk = parent;
        }
        route.Reverse();
        if (route.Count == 0) return;

        for (int anchor = 0; anchor < route.Count - 2; anchor++) {
            (int X, int Y, int Z) from = route[anchor];
            int shortcut = anchor;
            int lastCandidate = Math.Min(route.Count - 1, anchor + MaximumSmoothingDistance);
            for (int candidate = lastCandidate; candidate > anchor; candidate--) {
                (int X, int Y, int Z) to = route[candidate];
                if (to.Y != from.Y || !ClearSameLevelRoute(search, dimension, from.Y,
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float DistanceSquared(float x, float y, float z, float targetX, float targetY, float targetZ) {
        float dx = targetX - x;
        float dy = targetY - y;
        float dz = targetZ - z;
        return dx * dx + dy * dy + dz * dz;
    }

    static bool SafePosition(SearchWorkspace search, Dimension dimension, int x, int y, int z) {
        int index = search.TryGetGridIndex(x, y, z);
        if (index >= 0) return SafePosition(search, dimension, x, y, z, index);
        return SafePositionOverflow(search, dimension, x, y, z);
    }

    static bool SafePosition(SearchWorkspace search, Dimension dimension, int x, int y, int z, int nodeIndex) {
        if ((uint)nodeIndex < CellCount) {
            ref GridCell cell = ref search.Cells[nodeIndex];
            int gen = search.Generation;
            if (cell.SafeStamp == gen) return true;
            if (cell.SafeStamp == -gen) return false;

            bool safe = RandomStrollGoal.SafePosition(
                dimension, x, y, z, search.Width, search.Height,
                ref search.CachedChunk, ref search.CachedChunkX, ref search.CachedChunkZ);
            cell.SafeStamp = safe ? gen : -gen;

            return safe;
        }
        return SafePositionOverflow(search, dimension, x, y, z);
    }

    static bool SafePositionOverflow(SearchWorkspace search, Dimension dimension, int x, int y, int z) {
        var position = (x, y, z);
        if (search.OverflowSafe.TryGetValue(position, out bool safe)) return safe;
        safe = RandomStrollGoal.SafePosition(
            dimension, x, y, z, search.Width, search.Height,
            ref search.CachedChunk, ref search.CachedChunkX, ref search.CachedChunkZ);
        search.OverflowSafe.Add(position, safe);
        search.UsedOverflow = true;
        return safe;
    }

    static bool ClearSameLevelRoute(
        SearchWorkspace search,
        Dimension dimension,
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
            if (!SafePosition(search, dimension, x, y, z)) return false;
            if (x != previousX && z != previousZ &&
                (!SafePosition(search, dimension, x, y, previousZ) ||
                 !SafePosition(search, dimension, previousX, y, z))) return false;
            previousX = x;
            previousZ = z;
        }
        return true;
    }

    struct GridCell {
        public int VisitStamp;
        public int CostStamp;
        public int SafeStamp;
        public float Cost;
        public int Parent;
    }

    struct OverflowNode {
        public int X;
        public int Y;
        public int Z;
        public bool Visited;
        public bool HasCost;
        public float Cost;
        public int Parent;
    }

    sealed class SearchWorkspace {
        public readonly PriorityQueue<int, float> Open = new(128);
        public readonly GridCell[] Cells = new GridCell[CellCount];
        public readonly List<(int X, int Y, int Z)> Route = new(32);
        public readonly List<OverflowNode> OverflowNodes = [];
        public readonly Dictionary<(int X, int Y, int Z), int> OverflowIndices = [];
        public readonly Dictionary<(int X, int Y, int Z), bool> OverflowSafe = [];
        public bool UsedOverflow;
        public int Generation;
        public int OriginX;
        public int OriginY;
        public int OriginZ;
        public float Width;
        public float Height;
        public Chunk? CachedChunk;
        public int CachedChunkX;
        public int CachedChunkZ;

        public void Begin(int startX, int startY, int startZ, float width, float height) {
            Open.Clear();
            Route.Clear();
            if (UsedOverflow) {
                OverflowNodes.Clear();
                OverflowIndices.Clear();
                OverflowSafe.Clear();
                UsedOverflow = false;
            }
            if (++Generation == int.MaxValue) {
                Array.Clear(Cells);
                Generation = 1;
            }
            OriginX = startX - SearchRadius;
            OriginY = startY - SearchRadius;
            OriginZ = startZ - SearchRadius;
            Width = width;
            Height = height;
            CachedChunk = null;
            CachedChunkX = int.MinValue;
            CachedChunkZ = int.MinValue;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int TryGetGridIndex(int x, int y, int z) {
            int lx = x - OriginX;
            int ly = y - OriginY;
            int lz = z - OriginZ;
            if ((uint)lx < GridSize && (uint)ly < GridSize && (uint)lz < GridSize)
                return ly * GridPlane + lx * GridSize + lz;
            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetNodeIndex(int x, int y, int z) {
            int grid = TryGetGridIndex(x, y, z);
            if (grid >= 0) return grid;
            return GetOrAddOverflowNode(x, y, z);
        }

        int GetOrAddOverflowNode(int x, int y, int z) {
            var key = (x, y, z);
            if (OverflowIndices.TryGetValue(key, out int existing)) return existing;
            int index = CellCount + OverflowNodes.Count;
            OverflowNodes.Add(new OverflowNode { X = x, Y = y, Z = z, Parent = -1 });
            OverflowIndices.Add(key, index);
            UsedOverflow = true;
            return index;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void DecodeNode(int index, out int x, out int y, out int z) {
            if ((uint)index < CellCount) {
                int ly = index / GridPlane;
                int rem = index - ly * GridPlane;
                int lx = rem / GridSize;
                int lz = rem - lx * GridSize;
                x = OriginX + lx;
                y = OriginY + ly;
                z = OriginZ + lz;
                return;
            }
            OverflowNode node = OverflowNodes[index - CellCount];
            x = node.X;
            y = node.Y;
            z = node.Z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetStart(int index) {
            ref GridCell cell = ref Cells[index];
            cell.CostStamp = Generation;
            cell.Cost = 0;
            cell.Parent = -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsVisited(int index) {
            if ((uint)index < CellCount) return Cells[index].VisitStamp == Generation;
            return OverflowNodes[index - CellCount].Visited;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryMarkVisited(int index) {
            if ((uint)index < CellCount) {
                ref GridCell cell = ref Cells[index];
                if (cell.VisitStamp == Generation) return false;
                cell.VisitStamp = Generation;
                return true;
            }
            int overflow = index - CellCount;
            OverflowNode node = OverflowNodes[overflow];
            if (node.Visited) return false;
            node.Visited = true;
            OverflowNodes[overflow] = node;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float GetCost(int index) =>
            (uint)index < CellCount ? Cells[index].Cost : OverflowNodes[index - CellCount].Cost;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int GetParent(int index) =>
            (uint)index < CellCount ? Cells[index].Parent : OverflowNodes[index - CellCount].Parent;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryImproveCost(int index, float cost, int parent) {
            if ((uint)index < CellCount) {
                ref GridCell cell = ref Cells[index];
                if (cell.CostStamp == Generation && cell.Cost <= cost) return false;
                cell.CostStamp = Generation;
                cell.Cost = cost;
                cell.Parent = parent;
                return true;
            }
            int overflow = index - CellCount;
            OverflowNode node = OverflowNodes[overflow];
            if (node.HasCost && node.Cost <= cost) return false;
            node.HasCost = true;
            node.Cost = cost;
            node.Parent = parent;
            OverflowNodes[overflow] = node;
            return true;
        }
    }
}
