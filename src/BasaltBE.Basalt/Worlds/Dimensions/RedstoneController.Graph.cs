using System.Diagnostics;
using BasaltBE.Basalt.Blocks;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Logging;

namespace BasaltBE.Basalt.Worlds.Dimensions;

internal sealed partial class RedstoneController {
    const int BackgroundBuildThreshold = 256;
    const int ChunkLoadBudgetMilliseconds = 4;
    const byte WireFlag = 1;
    const byte SolidFlag = 2;
    GraphBuild? pendingGraph;
    GraphBuild? pendingInstall;

    internal void ChunkAdded(int x, int z) {
        if (pendingGraph is { } pending && pending.ObservedColumns.Contains((x, z)))
            pending.Invalidated = true;
        if (pendingInstall is { } install && install.ObservedColumns.Contains((x, z)))
            install.Invalidated = true;
    }

    internal void BlockTopologyChanged(int chunkX, int chunkZ, BlockPermutation previous, BlockPermutation current) {
        bool hasPending = pendingGraph is { } pending && pending.ObservedColumns.Contains((chunkX, chunkZ));
        bool hasInstall = pendingInstall is { } install && install.ObservedColumns.Contains((chunkX, chunkZ));
        if ((!hasPending && !hasInstall) || FlagsForGraph(previous) == FlagsForGraph(current)) return;

        if (hasPending) pendingGraph!.Invalidated = true;
        if (hasInstall) pendingInstall!.Invalidated = true;
    }

    bool UpdateGraphBuild(Dimension dimension, long deadline, ref bool budgetUsed, out bool startedGraph) {
        startedGraph = false;
        if (pendingGraph is { } pending) {
            if (Volatile.Read(ref pending.Finished) == 0) return true;

            pendingGraph = null;
            if (pending.Error is { } error) {
                dirty.UnionWith(pending.Roots);
                Logger.Scoped("Redstone").Warn($"Background wire graph rebuild failed: {error.Message}");
                return false;
            }

            if (!pending.Invalidated) {
                pendingInstall = pending;
            } else {
                using ProfilerZone discard = Profiler.Zone("Redstone.DiscardGraph");
                dirty.UnionWith(pending.Roots);
            }
        }

        if (pendingInstall is { } install) {
            if (install.Invalidated) {
                using (Profiler.Zone("Redstone.DiscardGraph")) {
                    List<GraphComponent> remaining = install.Result!;
                    for (int index = install.InstallIndex; index < remaining.Count; index++)
                        dirty.UnionWith(remaining[index].Wires);
                    foreach (Position root in install.Roots) {
                        if (!components.ContainsKey(root)) dirty.Add(root);
                    }
                }
                pendingInstall = null;
            } else {
                if (budgetUsed) return true;

                using ProfilerZone installZone = Profiler.Zone("Redstone.InstallGraph");
                List<GraphComponent> result = install.Result!;
                int installed = 0;
                while (install.InstallIndex < result.Count) {
                    if (installed > 0 && Stopwatch.GetTimestamp() >= deadline) {
                        budgetUsed = true;
                        return true;
                    }

                    GraphComponent graph = result[install.InstallIndex++];
                    if (Array.Exists(graph.Wires, chunkLoadRebuild.Contains)) {
                        foreach (Position wire in graph.Wires) chunkLoadRebuild.Add(wire);
                    }

                    List<(int Index, byte Power)> boundary = [];
                    foreach (int index in graph.Boundary) {
                        Position wire = graph.Wires[index];
                        BlockPermutation block = dimension.GetLoadedPermutation(wire.X, wire.Y, wire.Z) ?? BlockStorage.Air;
                        if (block.State.Values.GetValueOrDefault("redstone_signal") is int signal && signal > 0)
                            boundary.Add((index, (byte)Math.Min(signal, 15)));
                    }

                    InstallComponent(dimension, new Component(graph.Wires, graph.Neighbors, boundary.ToArray()), refreshSources: true);
                    installed++;
                }

                foreach (Position root in install.Roots) {
                    if (!components.ContainsKey(root) &&
                        dimension.GetLoadedPermutation(root.X, root.Y, root.Z) is { } block && IsWire(block))
                        dirty.Add(root);
                }

                pendingInstall = null;
                if (installed > 0 && Stopwatch.GetTimestamp() >= deadline) {
                    budgetUsed = true;
                    return dirty.Count != 0;
                }
            }
        }

        if (budgetUsed || dimension.World?.Server?.Started != true || chunkLoadRebuild.Count < BackgroundBuildThreshold ||
            dirty.Count < BackgroundBuildThreshold)
            return false;

        using ProfilerZone snapshot = Profiler.Zone("Redstone.SnapshotGraph");
        GraphBuild build = new(dirty.ToArray(), new HashSet<Position>(components.Keys));
        Queue<(int X, int Z)> columns = new();
        HashSet<(int X, int Z)> visited = build.ObservedColumns;
        foreach (Position root in build.Roots) {
            var column = (root.X >> 4, root.Z >> 4);
            if (visited.Add(column)) columns.Enqueue(column);
        }

        while (columns.TryDequeue(out var column)) {
            if (dimension.GetChunk(column.X, column.Z) is not { HasRedstone: true } chunk) continue;

            bool wireColumn = false;
            for (int y = dimension.MinimumY >> 4; y <= dimension.MaximumY >> 4; y++) {
                BlockStorage? layer = chunk.GetSubChunk(y)?.BaseLayer;
                if (layer is null) continue;
                bool hasWire = layer.UniformPermutation is { } uniform && IsWire(uniform);
                if (!hasWire) {
                    foreach (BlockPermutation permutation in layer.Palette) {
                        if (!IsWire(permutation)) continue;
                        hasWire = true;
                        break;
                    }
                }
                if (!hasWire) continue;

                wireColumn = true;
                build.Capture(chunk, y);
                foreach ((int x, int z) in HorizontalOffsets) {
                    if (dimension.GetChunk(chunk.X + x, chunk.Z + z) is { } neighbor)
                        build.Capture(neighbor, y);
                }
            }
            if (!wireColumn) continue;

            foreach ((int x, int z) in HorizontalOffsets) {
                var neighbor = (column.X + x, column.Z + z);
                if (visited.Add(neighbor)) columns.Enqueue(neighbor);
            }
        }

        if (!ThreadPool.UnsafeQueueUserWorkItem(static work => work.Build(), build, preferLocal: false))
            return false;

        pendingGraph = build;
        startedGraph = true;
        return true;
    }

    sealed record GraphComponent(Position[] Wires, int[] Neighbors, int[] Boundary);

    static byte FlagsForGraph(BlockPermutation permutation) =>
        (byte)((IsWire(permutation) ? WireFlag : 0) | (IsSolid(permutation) ? SolidFlag : 0));

    sealed class GraphBuild(Position[] roots, HashSet<Position> assigned) {
        readonly Dictionary<(int X, int Y, int Z), GraphSection> sections = [];
        readonly HashSet<(int X, int Z)> loaded = [];
        internal readonly HashSet<(int X, int Z)> ObservedColumns = [];
        internal bool Invalidated;
        internal Position[] Roots => roots;
        internal List<GraphComponent>? Result;
        internal int InstallIndex;
        internal Exception? Error;
        internal int Finished;

        internal void Capture(Chunk chunk, int y) {
            loaded.Add((chunk.X, chunk.Z));
            var key = (chunk.X, y, chunk.Z);
            if (sections.ContainsKey(key)) return;

            BlockStorage? layer = chunk.GetSubChunk(y)?.BaseLayer;
            if (layer is null || layer.UniformPermutation is { }) {
                sections.Add(key, new GraphSection(FlagsForGraph(layer?.UniformPermutation ?? BlockStorage.Air), null, null));
            } else {
                ReadOnlySpan<BlockPermutation> palette = layer.Palette;
                byte[] flags = new byte[palette.Length];
                for (int index = 0; index < flags.Length; index++) flags[index] = FlagsForGraph(palette[index]);
                sections.Add(key, new GraphSection(0, layer.Indices.ToArray(), flags));
            }
        }

        byte At(Position position) {
            if (!sections.TryGetValue((position.X >> 4, position.Y >> 4, position.Z >> 4), out GraphSection section)) return 0;
            if (section.Indices is not { } indices) return section.Uniform;

            return section.Palette![indices[BlockStorage.GetIndex(position.X & 15, position.Y & 15, position.Z & 15)]];
        }

        internal void Build() {
            try {
                using ProfilerZone profile = Profiler.Zone("Redstone.BuildGraphWorker");
                List<GraphComponent> result = [];
                List<Position> positions = [];
                Dictionary<Position, int> indices = [];
                List<int> links = [];
                List<int> boundary = [];
                foreach (Position root in roots) {
                    if (assigned.Contains(root) || (At(root) & WireFlag) == 0) continue;

                    positions.Clear();
                    indices.Clear();
                    links.Clear();
                    boundary.Clear();
                    positions.Add(root);
                    indices.Add(root, 0);
                    for (int index = 0; index < positions.Count; index++) {
                        Position position = positions[index];
                        bool atBoundary = false;
                        foreach ((int x, int z) in HorizontalOffsets) {
                            Position neighbor = new(position.X + x, position.Y, position.Z + z);
                            if (!loaded.Contains((neighbor.X >> 4, neighbor.Z >> 4))) {
                                atBoundary = true;
                                links.Add(-1);
                                links.Add(-1);
                                continue;
                            }

                            byte flags = At(neighbor);
                            links.Add((flags & WireFlag) != 0 ? AddWire(neighbor) : -1);
                            Position stepped = neighbor with { Y = neighbor.Y + ((flags & SolidFlag) != 0 ? 1 : -1) };
                            links.Add((At(stepped) & WireFlag) != 0 ? AddWire(stepped) : -1);
                        }
                        if (atBoundary) boundary.Add(index);
                    }

                    assigned.UnionWith(positions);
                    result.Add(new GraphComponent(positions.ToArray(), links.ToArray(), boundary.ToArray()));
                }
                Result = result;

                int AddWire(Position wire) {
                    if (indices.TryGetValue(wire, out int index)) return index;
                    index = positions.Count;
                    indices.Add(wire, index);
                    positions.Add(wire);
                    return index;
                }
            } catch (Exception error) {
                Error = error;
            } finally {
                Volatile.Write(ref Finished, 1);
            }
        }
    }

    readonly record struct GraphSection(byte Uniform, ushort[]? Indices, byte[]? Palette);
}
