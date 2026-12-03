using BasaltBE.Basalt.Blocks.Traits.Types;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Events.Blocks;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Warmup;
using System.Numerics;

namespace BasaltBE.Basalt.Blocks.Traits;

[Warmup(RunStaticConstructor = true)]
[BlockTraitAppliesTo(
    "minecraft:water",
    "minecraft:flowing_water",
    "minecraft:lava",
    "minecraft:flowing_lava"
)]
public sealed class FluidTrait : BlockTrait {
    internal static FluidContact GetContact(Dimension dimension, Vector3 position, float width, float height, float eyeHeight, bool flow) {
        FluidContact result = default;
        int minX = (int)MathF.Floor(position.X - width * 0.5f + 0.001f);
        int maxX = (int)MathF.Floor(position.X + width * 0.5f - 0.001f);
        int minY = Math.Max(dimension.MinimumY, (int)MathF.Floor(position.Y + 0.001f));
        int maxY = Math.Min(dimension.MaximumY, (int)MathF.Floor(position.Y + height - 0.001f));
        int minZ = (int)MathF.Floor(position.Z - width * 0.5f + 0.001f);
        int maxZ = (int)MathF.Floor(position.Z + width * 0.5f - 0.001f);
        int eyeX = (int)MathF.Floor(position.X);
        int eyeZ = (int)MathF.Floor(position.Z);
        float eyeY = position.Y + eyeHeight;
        int waterBlocks = 0;
        int lavaBlocks = 0;
        Chunk? cachedChunk = null;
        int cachedChunkX = int.MinValue;
        int cachedChunkZ = int.MinValue;
        for (int x = minX; x <= maxX; x++) {
            int chunkX = x >> 4;
            int localX = x & 15;
            for (int z = minZ; z <= maxZ; z++) {
                int chunkZ = z >> 4;
                if (chunkX != cachedChunkX || chunkZ != cachedChunkZ) {
                    cachedChunk = dimension.GetChunk(chunkX, chunkZ);
                    cachedChunkX = chunkX;
                    cachedChunkZ = chunkZ;
                }
                if (cachedChunk is not { } chunk) continue;

                int localZ = z & 15;
                int column = BlockStorage.GetIndex(localX, 0, localZ);
                SubChunk? section = null;
                int sectionY = int.MinValue;
                for (int y = minY; y <= maxY; y++) {
                    int subY = y >> 4;
                    if (sectionY != subY) {
                        sectionY = subY;
                        section = chunk.GetSubChunk(subY);
                    }
                    if (section is null || section.Empty) {
                        y = (subY << 4) + 15;
                        continue;
                    }

                    int cellY = y & 15;
                    int layerCount = section.LayerCount;
                    for (int layer = 0; layer < layerCount; layer++) {
                        BlockPermutation block = section.GetPermutationAt(column + cellY, layer);
                        CachedCollision info = block.GetCollisionInfo();
                        BlockCollisionFlags flags = info.Flags;
                        if ((flags & BlockCollisionFlags.FluidOrFire) == 0) continue;

                        bool water = (flags & BlockCollisionFlags.Water) != 0;
                        bool lava = (flags & BlockCollisionFlags.Lava) != 0;
                        if (!water && !lava) {
                            result.Fire = true;
                            result.SoulFire |= (flags & BlockCollisionFlags.SoulFire) != 0;
                            continue;
                        }
                        float surface = y + info.FluidSurfaceHeight;
                        BlockPermutation above = cellY == 15
                            ? chunk.GetPermutation(localX, y + 1, localZ, layer)
                            : section.GetPermutationAt(column + cellY + 1, layer);
                        BlockCollisionFlags aboveFlags = above.GetCollisionInfo().Flags;
                        if (water ? (aboveFlags & BlockCollisionFlags.Water) != 0
                            : (aboveFlags & BlockCollisionFlags.Lava) != 0)
                            surface = y + 1;
                        float depth = surface - position.Y;
                        if (depth <= 0.001f) continue;

                        bool head = x == eyeX && z == eyeZ && eyeY >= y && eyeY < surface;
                        if (water) {
                            result.WaterDepth = Math.Max(result.WaterDepth, depth);
                            result.HeadInWater |= head;
                            if (flow) {
                                result.WaterFlow += GetFlow(dimension, x, y, z, block, layer);
                                waterBlocks++;
                            }
                        } else {
                            result.LavaDepth = Math.Max(result.LavaDepth, depth);
                            result.HeadInLava |= head;
                            if (flow) {
                                result.LavaFlow += GetFlow(dimension, x, y, z, block, layer);
                                lavaBlocks++;
                            }
                        }
                    }
                }
            }
        }
        if (waterBlocks > 0) result.WaterFlow /= waterBlocks;
        if (lavaBlocks > 0) result.LavaFlow /= lavaBlocks;
        return result;
    }

    internal static float SurfaceHeight(BlockPermutation block) {
        int depth = block.State.Values.GetValueOrDefault("liquid_depth") is int level ? level : 0;
        return depth >= 8 ? 8f / 9 : (8 - depth) / 9f;
    }

    internal static Vector3 GetFlow(Dimension dimension, int x, int y, int z, BlockPermutation block, int layer) {
        CachedCollision blockInfo = block.GetCollisionInfo();
        BlockCollisionFlags fluidFlag = (blockInfo.Flags & BlockCollisionFlags.Lava) != 0
            ? BlockCollisionFlags.Lava
            : BlockCollisionFlags.Water;
        float height = blockInfo.FluidSurfaceHeight;
        Vector3 flow = default;
        bool wall = false;
        bool falling = blockInfo.FluidFalling;
        foreach ((int dx, _, int dz) in BlockDirections.OffsetByFace.AsSpan(2)) {
            BlockPermutation? neighbor = dimension.GetLoadedPermutation(x + dx, y, z + dz, layer);
            if (neighbor is null) continue;

            CachedCollision neighborInfo = neighbor.GetCollisionInfo();
            bool matching = (neighborInfo.Flags & fluidFlag) != 0;
            float difference = 0;
            if (matching) {
                difference = height - neighborInfo.FluidSurfaceHeight;
            } else if ((neighborInfo.Flags & (BlockCollisionFlags.Water | BlockCollisionFlags.Lava)) == 0 && !neighborInfo.Solid) {
                BlockPermutation? below = dimension.GetLoadedPermutation(x + dx, y - 1, z + dz, layer);
                if (below is not null && below.GetCollisionInfo() is { } belowInfo && (belowInfo.Flags & fluidFlag) != 0)
                    difference = height - (belowInfo.FluidSurfaceHeight - 8f / 9);
            }
            flow.X += dx * difference;
            flow.Z += dz * difference;
            if (falling && !wall) {
                wall = !matching && neighborInfo.Solid;
                if (!wall) {
                    BlockPermutation? upper = dimension.GetLoadedPermutation(x + dx, y + 1, z + dz, layer);
                    wall = upper is not null && upper.GetCollisionInfo().Solid;
                }
            }
        }
        if (falling && wall) {
            if (flow.LengthSquared() > 0) flow = Vector3.Normalize(flow);
            flow.Y -= 6;
        }

        return flow.LengthSquared() > 0 ? Vector3.Normalize(flow) : default;
    }

    static readonly BlockPermutation?[] WaterLevels = new BlockPermutation?[16];
    static readonly BlockPermutation?[] LavaLevels = new BlockPermutation?[16];
    static readonly BlockPermutation WaterSource = BlockPalette.FindDefaultPermutation("minecraft:water")!;
    static readonly BlockPermutation LavaSource = BlockPalette.FindDefaultPermutation("minecraft:lava")!;

    static FluidTrait() {
        if (BlockPalette.FindDefaultPermutation("minecraft:flowing_water") is { } flowingWater) {
            for (int level = 0; level < 16; level++)
                WaterLevels[level] = BlockPalette.Find("minecraft:flowing_water", flowingWater.State, "liquid_depth", level);
        }
        if (BlockPalette.FindDefaultPermutation("minecraft:flowing_lava") is { } flowingLava) {
            for (int level = 0; level < 16; level++)
                LavaLevels[level] = BlockPalette.Find("minecraft:flowing_lava", flowingLava.State, "liquid_depth", level);
        }
    }

    internal override bool HasScheduledUpdates => true;

    public override void OnPlaced(Dimension dimension, int x, int y, int z) {
        BlockPermutation block = dimension.GetPermutation(x, y, z);
        if (OtherFluid(block.Identifier, false) && TouchesWater(dimension, x, y, z)) {
            React(dimension, x, y, z, block);
            return;
        }

        if (Fluid(block.Identifier)) dimension.ScheduleBlockUpdate(x, y, z, Delay(dimension, block.Identifier));
    }

    public override bool OnNeighborUpdate(Dimension dimension, int x, int y, int z, BlockPermutation neighbor) {
        BlockPermutation? block = dimension.GetLoadedPermutation(x, y, z);
        if (block is null || !Fluid(block.Identifier)) return false;

        bool lava = block.Identifier is "minecraft:lava" or "minecraft:flowing_lava";
        if (lava && OtherFluid(neighbor.Identifier, lava)) {
            React(dimension, x, y, z, block);
            return false;
        }
        if (Fluid(neighbor.Identifier) && !OtherFluid(neighbor.Identifier, lava)) {
            int currentLevel = block.State.Values.GetValueOrDefault("liquid_depth") is int level ? level : 0;
            int neighborLevel = neighbor.State.Values.GetValueOrDefault("liquid_depth") is int neighborValue ? neighborValue : 0;
            bool neighborSource = neighbor.Identifier == (lava ? "minecraft:lava" : "minecraft:water") && neighborLevel == 0;
            if (currentLevel == 0) {
                if (!neighborSource) return false;
            } else if ((neighborLevel >= 8 ? 0 : neighborLevel) + (lava ? 2 : 1) > currentLevel) {
                return false;
            }
        }

        dimension.ScheduleBlockUpdate(x, y, z, Delay(dimension, block.Identifier));
        return false;
    }

    public override bool OnNeighborUpdate(
        Dimension dimension,
        int x,
        int y,
        int z,
        BlockPermutation previous,
        BlockPermutation neighbor
    ) {
        BlockPermutation? block = dimension.GetLoadedPermutation(x, y, z);
        if (block is null || !Fluid(block.Identifier)) return false;

        bool lava = block.Identifier is "minecraft:lava" or "minecraft:flowing_lava";
        if (lava && OtherFluid(neighbor.Identifier, lava)) {
            React(dimension, x, y, z, block);
            return false;
        }
        bool previousFluid = Fluid(previous.Identifier) && !OtherFluid(previous.Identifier, lava);
        bool neighborFluid = Fluid(neighbor.Identifier) && !OtherFluid(neighbor.Identifier, lava);
        if (neighborFluid) {
            int neighborLevel = neighbor.State.Values.GetValueOrDefault("liquid_depth") is int newLevel ? newLevel : 0;
            int currentLevel = block.State.Values.GetValueOrDefault("liquid_depth") is int level ? level : 0;
            bool previousSource = previousFluid &&
                previous.Identifier == (lava ? "minecraft:lava" : "minecraft:water") &&
                previous.State.Values.GetValueOrDefault("liquid_depth") is 0;
            bool neighborSource = neighbor.Identifier == (lava ? "minecraft:lava" : "minecraft:water") && neighborLevel == 0;
            if (!previousFluid) {
                if (currentLevel == 0) {
                    if (!neighborSource) return false;
                } else if (!neighborSource && (neighborLevel >= 8 ? 0 : neighborLevel) + (lava ? 2 : 1) > currentLevel) {
                    return false;
                }
            } else {
                int previousLevel = previous.State.Values.GetValueOrDefault("liquid_depth") is int oldLevel ? oldLevel : 0;
                if (previousLevel == neighborLevel && previousSource == neighborSource) return false;

                if (previousSource == neighborSource) {
                    if (currentLevel == 0) return false;

                    int previousFlowLevel = previousLevel >= 8 ? 0 : previousLevel;
                    int neighborFlowLevel = neighborLevel >= 8 ? 0 : neighborLevel;
                    if (Math.Min(previousFlowLevel, neighborFlowLevel) + (lava ? 2 : 1) > currentLevel) return false;
                }
            }
        }

        dimension.ScheduleBlockUpdate(x, y, z, Delay(dimension, block.Identifier));
        return false;
    }

    internal override void OnScheduledUpdate(Dimension dimension, int x, int y, int z, BlockPermutation current) {
        using ProfilerZone zone = Profiler.Zone("Fluid.ScheduledUpdate");
        if (!Fluid(current.Identifier)) return;

        bool lava = current.Identifier is "minecraft:lava" or "minecraft:flowing_lava";
        if (lava && TouchesWater(dimension, x, y, z)) {
            React(dimension, x, y, z, current);
            return;
        }
        int level = current.State.Values.GetValueOrDefault("liquid_depth") is int value ? value : 0;
        int drop = lava ? 2 : 1;

        if (level > 0) {
            int recalculatedLevel = int.MaxValue;
            int sources = 0;
            bool hasUnloadedNeighbor = false;

            for (int face = 2; face < 6; face++) {
                (int offsetX, int offsetY, int offsetZ) = BlockDirections.OffsetByFace[face];
                BlockPermutation? neighbor = dimension.GetLoadedPermutation(x + offsetX, y + offsetY, z + offsetZ);
                if (neighbor is null) {
                    hasUnloadedNeighbor = true;
                    continue;
                }
                if (!Fluid(neighbor.Identifier) || OtherFluid(neighbor.Identifier, lava)) continue;

                int neighborLevel = neighbor.State.Values.GetValueOrDefault("liquid_depth") is int neighborValue
                    ? neighborValue
                    : 0;
                if (neighbor.Identifier == (lava ? "minecraft:lava" : "minecraft:water")) sources++;
                recalculatedLevel = Math.Min(recalculatedLevel, neighborLevel >= 8 ? 0 : neighborLevel);
            }

            BlockPermutation? above = dimension.GetLoadedPermutation(x, y + 1, z);
            bool fallingFromAbove = above is not null && Fluid(above.Identifier) && !OtherFluid(above.Identifier, lava);
            if (fallingFromAbove) recalculatedLevel = 8;
            else if (recalculatedLevel != int.MaxValue) recalculatedLevel += drop;

            if (!lava && sources >= 2 && Solid(dimension.GetLoadedPermutation(x, y - 1, z))) recalculatedLevel = 0;

            if (!hasUnloadedNeighbor || recalculatedLevel == 8) {
                if (recalculatedLevel > 7 && !fallingFromAbove) {
                    if (dimension.SetPermutation(x, y, z, BlockStorage.Air)) {
                        dimension.QueueFluidBlockUpdate(x, y, z, BlockStorage.Air);
                        dimension.UpdateNeighbors(x, y, z, current);
                    }
                    return;
                }

                if (recalculatedLevel != level) {
                    if (recalculatedLevel == 0 && !lava) SetFluid(dimension, x, y, z, "minecraft:water", 0);
                    else SetFluid(dimension, x, y, z, lava ? "minecraft:flowing_lava" : "minecraft:flowing_water", recalculatedLevel);
                    current = dimension.GetLoadedPermutation(x, y, z)!;
                    level = recalculatedLevel;
                }
            }
        }

        BlockPermutation? below = y > dimension.MinimumY ? dimension.GetLoadedPermutation(x, y - 1, z) : null;
        if (below is not null && Fluid(below.Identifier) && OtherFluid(below.Identifier, lava)) {
            if (lava) React(dimension, x, y, z, current);
            else React(dimension, x, y - 1, z, below);
            return;
        }
        if (below is not null && BlockPalette.Replaceable(below) &&
            !(below.Identifier == (lava ? "minecraft:lava" : "minecraft:water") &&
                below.State.Values.GetValueOrDefault("liquid_depth") is 0)) {
            Spread(dimension, x, y - 1, z, lava, 8);
            if (SourceCount(dimension, x, y, z, lava) >= 3) SpreadSides(dimension, x, y, z, level, lava);
            return;
        }

        bool waterHole = below is not null && BlockPalette.Replaceable(below);
        if (level == 0 || !waterHole) SpreadSides(dimension, x, y, z, level, lava);
    }

    static void SpreadSides(Dimension dimension, int x, int y, int z, int level, bool lava) {
        using ProfilerZone zone = Profiler.Zone("Fluid.SpreadSides");
        int nextLevel = level == 0 || level >= 8 ? (lava ? 2 : 1) : level + (lava ? 2 : 1);
        if (nextLevel > 7) return;

        int maximumDistance = lava ? (dimension.Type == DimensionType.Nether ? 4 : 2) : 4;
        int radius = maximumDistance + 1;
        int width = radius * 2 + 1;
        int cellCount = width * width;
        Span<byte> distances = stackalloc byte[cellCount];
        distances.Fill(byte.MaxValue);
        Span<byte> directions = stackalloc byte[cellCount];
        Span<byte> cells = stackalloc byte[cellCount];
        cells.Clear();
        Span<int> queue = stackalloc int[cellCount];
        int origin = radius * width + radius;
        bool hasUsefulSide = false;
        int tail = 0;

        for (int face = 2; face < 6; face++) {
            (int offsetX, int offsetY, int offsetZ) = BlockDirections.OffsetByFace[face];
            int index = (radius + offsetX) * width + radius + offsetZ;
            BlockPermutation? block = dimension.GetLoadedPermutation(x + offsetX, y, z + offsetZ);
            if (!CanReceive(block, lava)) {
                cells[index] = 1;
                continue;
            }
            cells[index] = 3;

            if (!Fluid(block!.Identifier) || OtherFluid(block.Identifier, lava) ||
                block.Identifier is "minecraft:flowing_water" or "minecraft:flowing_lava" &&
                block.State.Values.GetValueOrDefault("liquid_depth") is int targetLevel && targetLevel > nextLevel)
                hasUsefulSide = true;

            distances[index] = 1;
            directions[index] = (byte)(1 << (face - 2));
            queue[tail++] = index;
        }

        if (!hasUsefulSide) return;

        byte bestDirections = 0;
        int bestDistance = int.MaxValue;
        if (y > dimension.MinimumY) {
            int head = 0;
            while (head < tail) {
                int index = queue[head++];
                int distance = distances[index];
                int dropDistance = distance - 1;
                if (dropDistance > maximumDistance || dropDistance > bestDistance) continue;

                int cellX = index / width;
                int cellZ = index % width;
                BlockPermutation? belowBlock = dimension.GetLoadedPermutation(
                    x + cellX - radius, y - 1, z + cellZ - radius
                );
                if (belowBlock is not null && BlockPalette.Replaceable(belowBlock)) {
                    if (dropDistance < bestDistance) {
                        bestDistance = dropDistance;
                        bestDirections = directions[index];
                    } else bestDirections |= directions[index];
                }

                if (dropDistance == maximumDistance || dropDistance >= bestDistance) continue;

                for (int face = 2; face < 6; face++) {
                    (int offsetX, int offsetY, int offsetZ) = BlockDirections.OffsetByFace[face];
                    int nextX = cellX + offsetX;
                    int nextZ = cellZ + offsetZ;
                    if ((uint)nextX >= (uint)width || (uint)nextZ >= (uint)width) continue;

                    int nextIndex = nextX * width + nextZ;
                    if (nextIndex == origin) continue;
                    byte nextDistance = (byte)(distance + 1);
                    if (distances[nextIndex] < nextDistance) continue;

                    if ((cells[nextIndex] & 1) == 0) {
                        BlockPermutation? nextBlock = dimension.GetLoadedPermutation(
                            x + nextX - radius, y, z + nextZ - radius
                        );
                        cells[nextIndex] = (byte)((cells[nextIndex] & 0b11111100) |
                            (CanReceive(nextBlock, lava) ? 3 : 1));
                    }
                    if ((cells[nextIndex] & 2) == 0) continue;

                    if (distances[nextIndex] == nextDistance) {
                        directions[nextIndex] |= directions[index];
                        continue;
                    }

                    distances[nextIndex] = nextDistance;
                    directions[nextIndex] = directions[index];
                    queue[tail++] = nextIndex;
                }
            }
        }

        for (int face = 2; face < 6; face++) {
            (int offsetX, int offsetY, int offsetZ) = BlockDirections.OffsetByFace[face];
            int nextX = x + offsetX;
            int nextY = y + offsetY;
            int nextZ = z + offsetZ;
            int direction = 1 << (face - 2);
            if (bestDistance != int.MaxValue && (bestDirections & direction) == 0) continue;

            BlockPermutation? target = dimension.GetLoadedPermutation(nextX, nextY, nextZ);
            if (!CanReceive(target, lava)) continue;

            if (target is not null && Fluid(target.Identifier)) {
                if (OtherFluid(target.Identifier, lava)) {
                    if (lava) React(dimension, x, y, z, dimension.GetLoadedPermutation(x, y, z)!);
                    else React(dimension, nextX, nextY, nextZ, target);
                } else if ((target.Identifier is "minecraft:flowing_water" or "minecraft:flowing_lava") &&
                    target.State.Values.GetValueOrDefault("liquid_depth") is int targetLevel && targetLevel > nextLevel) {
                    BlockPermutation? updated = (lava ? LavaLevels : WaterLevels)[nextLevel];
                    if (updated is not null) SetFluid(dimension, nextX, nextY, nextZ, updated.Identifier, nextLevel, updated);
                }
            } else Spread(dimension, nextX, nextY, nextZ, lava, nextLevel);
        }
    }

    static bool CanReceive(BlockPermutation? block, bool lava) => block is not null &&
        BlockPalette.Replaceable(block) && !(block.Identifier == (lava ? "minecraft:lava" : "minecraft:water") &&
            block.State.Values.GetValueOrDefault("liquid_depth") is 0);

    static int SourceCount(Dimension dimension, int x, int y, int z, bool lava) {
        int sources = 0;
        for (int face = 2; face < 6; face++) {
            (int offsetX, int offsetY, int offsetZ) = BlockDirections.OffsetByFace[face];
            BlockPermutation? neighbor = dimension.GetLoadedPermutation(x + offsetX, y + offsetY, z + offsetZ);
            if (neighbor?.Identifier == (lava ? "minecraft:lava" : "minecraft:water") &&
                neighbor.State.Values.GetValueOrDefault("liquid_depth") is 0)
                sources++;
        }

        return sources;
    }

    static void Spread(Dimension dimension, int x, int y, int z, bool lava, int level) {
        BlockPermutation? current = dimension.GetLoadedPermutation(x, y, z);
        if (current is null) return;
        if (Fluid(current.Identifier)) {
            if (OtherFluid(current.Identifier, lava)) React(dimension, x, y, z, current);
            else if (current.Identifier is "minecraft:flowing_water" or "minecraft:flowing_lava" &&
                current.State.Values.GetValueOrDefault("liquid_depth") is int currentLevel &&
                (level == 8 ? currentLevel is > 0 and < 8 : currentLevel > level && currentLevel < 8)) {
                BlockPermutation? strongerFlowing = (lava ? LavaLevels : WaterLevels)[level];
                if (strongerFlowing is not null) SetFluid(dimension, x, y, z, strongerFlowing.Identifier, level, strongerFlowing);
            }
            return;
        }
        if (!BlockPalette.Replaceable(current)) return;

        BlockPermutation? flowing = (lava ? LavaLevels : WaterLevels)[level];
        if (flowing is null) return;
        SetFluid(dimension, x, y, z, flowing.Identifier, level, flowing);
    }

    static void React(Dimension dimension, int x, int y, int z, BlockPermutation fluid) {
        if (fluid.Identifier is not ("minecraft:lava" or "minecraft:flowing_lava")) return;

        BlockPermutation? result = LavaReaction(fluid);
        if (result is not null) SetFluid(dimension, x, y, z, result.Identifier, 0, result, reacted: true);
    }

    static BlockPermutation? LavaReaction(BlockPermutation fluid) =>
        BlockPalette.FindDefaultPermutation(fluid.Identifier == "minecraft:lava" &&
            fluid.State.Values.GetValueOrDefault("liquid_depth") is 0
                ? "minecraft:obsidian"
                : "minecraft:cobblestone");

    static bool TouchesWater(Dimension dimension, int x, int y, int z) {
        foreach ((int offsetX, int offsetY, int offsetZ) in BlockDirections.OffsetByFace) {
            BlockPermutation? neighbor = dimension.GetLoadedPermutation(x + offsetX, y + offsetY, z + offsetZ);
            if (neighbor is not null && OtherFluid(neighbor.Identifier, true)) return true;
        }

        return false;
    }

    static void SetFluid(
        Dimension dimension, int x, int y, int z, string identifier, int level,
        BlockPermutation? permutation = null, bool reacted = false
    ) {
        using ProfilerZone zone = Profiler.Zone("Fluid.SetFluid");
        if (permutation is null) {
            if (identifier == "minecraft:water") permutation = WaterSource;
            else if (identifier == "minecraft:lava") permutation = LavaSource;
            else if ((uint)level < 16)
                permutation = (identifier == "minecraft:flowing_lava" ? LavaLevels : WaterLevels)[level];
        }

        BlockPermutation? previous = dimension.GetLoadedPermutation(x, y, z);
        if (permutation is null || previous is null) return;
        if (OtherFluid(permutation.Identifier, false) && TouchesWater(dimension, x, y, z) &&
            LavaReaction(permutation) is { } solid) {
            permutation = solid;
            reacted = true;
        }
        if (reacted && dimension.World?.Server?.Events is { } events && events.HasSubscribers<BlockFormEvent>()) {
            BlockFormEvent forming = new(dimension, new BlockPos { X = x, Y = y, Z = z }, previous, permutation);
            events.Emit(forming);
            if (forming.IsCanceled() || dimension.GetLoadedPermutation(x, y, z) != previous) return;
            permutation = forming.Permutation;
        }

        if (!dimension.SetPermutation(x, y, z, permutation)) return;

        dimension.QueueFluidBlockUpdate(x, y, z, permutation);
        if (reacted && !dimension.GetChunkViewers(x >> 4, z >> 4).IsEmpty) {
            dimension.Broadcast(new LevelSoundEventPacket {
                SoundEvent = "fizz",
                Position = new Vec3 { X = x + 0.5f, Y = y + 0.5f, Z = z + 0.5f },
                ActorUniqueId = -1
            }, x >> 4, z >> 4);
        }
        dimension.UpdateNeighbors(x, y, z, previous);
        if (Fluid(permutation.Identifier)) dimension.ScheduleBlockUpdate(x, y, z, Delay(dimension, permutation.Identifier));
    }

    static bool Solid(BlockPermutation? block) => block is not null && block.GetCollisionInfo().Solid;

    static bool Fluid(string identifier) => identifier is
        "minecraft:water" or "minecraft:flowing_water" or "minecraft:lava" or "minecraft:flowing_lava";

    static bool OtherFluid(string identifier, bool lava) => lava
        ? identifier is "minecraft:water" or "minecraft:flowing_water"
        : identifier is "minecraft:lava" or "minecraft:flowing_lava";

    static ulong Delay(Dimension dimension, string identifier) =>
        identifier is "minecraft:lava" or "minecraft:flowing_lava"
            ? (dimension.Type == DimensionType.Nether ? 10UL : 30UL)
            : 5UL;
}
