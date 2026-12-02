using System.Text.Json.Serialization;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using Basalt.Binary;
using BasaltBE.Nbt.Types;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Blocks;

[Flags]
internal enum BlockCollisionFlags : byte {
    None = 0,
    Empty = 1 << 0,
    FullCube = 1 << 1,
    SafeFloor = 1 << 2,
    PathBodyHazard = 1 << 3,
    Water = 1 << 4,
    Lava = 1 << 5,
    Fire = 1 << 6,
    SoulFire = 1 << 7,
    FluidOrFire = Water | Lava | Fire
}

internal sealed class CachedCollision(
    BlockCollisionBox[] boxes,
    BlockCollisionFlags flags,
    float surfaceFriction,
    bool solid,
    float fluidSurfaceHeight = 0,
    bool fluidFalling = false
) {
    internal static readonly BlockCollisionBox[] FullCubeBoxes = [new(0, 0, 0, 1, 1, 1)];

    public readonly BlockCollisionBox[] Boxes = boxes;
    public readonly BlockCollisionFlags Flags = flags;
    public readonly float SurfaceFriction = surfaceFriction;
    public readonly bool Solid = solid;
    public readonly float FluidSurfaceHeight = fluidSurfaceHeight;
    public readonly bool FluidFalling = fluidFalling;
}

public sealed class BlockPermutation {
    [JsonInclude, JsonPropertyName("identifier")]
    public string Identifier = string.Empty;

    [JsonInclude, JsonPropertyName("hash")]
    public int Hash;

    [JsonIgnore]
    internal int NetworkId;

    [JsonInclude, JsonPropertyName("state")]
    public BlockState State = new();

    [JsonIgnore]
    private CachedCollision? collisionCache;

    [JsonIgnore]
    private byte[]? levelDbNbt;

    [JsonIgnore]
    private byte blocksHeightFlag;

    [JsonIgnore]
    private byte randomTickFlag;

    internal byte[] GetLevelDbNbt() {
        if (levelDbNbt is { } cached) return cached;

        CompoundTag tag = BlockStorage.CreatePermutationTag(this);
        byte[] encoded = new byte[tag.GetSize(Options.LittleEndian)];
        int offset = 0;
        BasaltBE.Nbt.Nbt.Write(tag, encoded, ref offset, Options.LittleEndian);
        if (BlockPalette.Frozen || !BlockPalette.IsCustomBlock(Identifier))
            levelDbNbt = encoded;
        return encoded;
    }

    internal bool BlocksHeight() {
        byte cached = blocksHeightFlag;
        if (cached != 0) return cached == 2;

        bool blocks = BlockPalette.FindType(Identifier) is { Opacity: > 0 } or { Solid: true } or { Liquid: true };
        if (BlockPalette.Frozen || !BlockPalette.IsCustomBlock(Identifier))
            blocksHeightFlag = blocks ? (byte)2 : (byte)1;
        return blocks;
    }

    internal bool HasRandomTicks() {
        byte cached = randomTickFlag;
        if (cached != 0) return cached == 2;

        bool randomTicks = BlockPalette.HasRandomTicks(Identifier);
        if (BlockPalette.Frozen)
            randomTickFlag = randomTicks ? (byte)2 : (byte)1;
        return randomTicks;
    }

    internal CachedCollision GetCollisionInfo() {
        if (collisionCache is { } cached) return cached;

        CachedCollision info = ComputeCollisionInfo();
        if (BlockPalette.Frozen || !BlockPalette.IsCustomBlock(Identifier))
            collisionCache = info;
        return info;
    }

    internal float GetSurfaceFriction() => GetCollisionInfo().SurfaceFriction;

    internal bool IsFluidOrFire() => (GetCollisionInfo().Flags & BlockCollisionFlags.FluidOrFire) != 0;

    public int GetCollisionBoxes(Span<BlockCollisionBox> boxes) {
        if (boxes.Length < 5)
            throw new ArgumentException("Collision queries require space for five boxes.", nameof(boxes));

        BlockCollisionBox[] cached = GetCollisionInfo().Boxes;
        if (cached.Length == 0) return 0;
        if (cached.Length == 1) {
            boxes[0] = cached[0];
            return 1;
        }
        cached.AsSpan().CopyTo(boxes);
        return cached.Length;
    }

    private CachedCollision ComputeCollisionInfo() {
        Span<BlockCollisionBox> buffer = stackalloc BlockCollisionBox[5];
        BlockType? type = BlockPalette.FindType(Identifier);
        int count = ComputeCollisionBoxes(buffer, type);

        BlockCollisionBox[] boxes;
        BlockCollisionFlags flags = BlockCollisionFlags.None;
        if (count == 0) {
            boxes = [];
            flags |= BlockCollisionFlags.Empty;
        } else if (count == 1 && buffer[0] is { MinX: 0, MinY: 0, MinZ: 0, MaxX: 1, MaxY: 1, MaxZ: 1 }) {
            boxes = CachedCollision.FullCubeBoxes;
            flags |= BlockCollisionFlags.FullCube;
        } else {
            boxes = buffer[..count].ToArray();
        }

        switch (Identifier) {
            case "minecraft:water":
            case "minecraft:flowing_water":
                flags |= BlockCollisionFlags.Water | BlockCollisionFlags.PathBodyHazard;
                break;

            case "minecraft:lava":
            case "minecraft:flowing_lava":
                flags |= BlockCollisionFlags.Lava | BlockCollisionFlags.PathBodyHazard;
                break;

            case "minecraft:fire":
                flags |= BlockCollisionFlags.Fire | BlockCollisionFlags.PathBodyHazard;
                break;

            case "minecraft:soul_fire":
                flags |= BlockCollisionFlags.Fire | BlockCollisionFlags.SoulFire | BlockCollisionFlags.PathBodyHazard;
                break;

            case "minecraft:magma":
            case "minecraft:cactus":
                flags |= BlockCollisionFlags.PathBodyHazard;
                break;
        }

        bool unsafeFloor = Identifier is
            "minecraft:magma" or
            "minecraft:fire" or
            "minecraft:soul_fire" or
            "minecraft:cactus";

        if (!unsafeFloor) {
            for (int index = 0; index < count; index++) {
                BlockCollisionBox box = buffer[index];
                bool reachesTop = box.MaxY >= 1 - 0.001f;
                bool coversCenter = 0.5f >= box.MinX && 0.5f <= box.MaxX && 0.5f >= box.MinZ && 0.5f <= box.MaxZ;
                if (reachesTop && coversCenter) {
                    flags |= BlockCollisionFlags.SafeFloor;
                    break;
                }
            }
        }

        bool solid = type?.Solid == true;
        float surfaceFriction = solid && float.IsFinite(type!.Friction)
            ? Math.Clamp(type.Friction, 0.6f, 0.99f)
            : 0.6f;

        float fluidSurfaceHeight = 0;
        bool fluidFalling = false;
        if ((flags & (BlockCollisionFlags.Water | BlockCollisionFlags.Lava)) != 0) {
            int depth = State.Values.GetValueOrDefault("liquid_depth") is int level ? level : 0;
            fluidFalling = depth >= 8;
            fluidSurfaceHeight = fluidFalling ? 8f / 9 : (8 - depth) / 9f;
        }

        return new CachedCollision(boxes, flags, surfaceFriction, solid, fluidSurfaceHeight, fluidFalling);
    }

    private int ComputeCollisionBoxes(Span<BlockCollisionBox> boxes, BlockType? type) {
        if (Identifier is "minecraft:air" or "minecraft:cave_air" or "minecraft:void_air" or
            "minecraft:water" or "minecraft:flowing_water" or "minecraft:lava" or "minecraft:flowing_lava")
            return 0;

        if (type?.CollisionBoxes is { } customBoxes) {
            customBoxes.AsSpan().CopyTo(boxes);
            return customBoxes.Length;
        }

        if (Identifier is "minecraft:chest" or "minecraft:trapped_chest" or "minecraft:ender_chest") {
            boxes[0] = new(1f / 16, 0, 1f / 16, 15f / 16, 14f / 16, 15f / 16);
            return 1;
        }

        if (Identifier == "minecraft:hopper") {
            boxes[0] = new(0.25f, 0, 0.25f, 0.75f, 0.625f, 0.75f);
            boxes[1] = new(0, 0.625f, 0, 1, 1, 0.125f);
            boxes[2] = new(0, 0.625f, 0.875f, 1, 1, 1);
            boxes[3] = new(0, 0.625f, 0.125f, 0.125f, 1, 0.875f);
            boxes[4] = new(0.875f, 0.625f, 0.125f, 1, 1, 0.875f);
            return 5;
        }

        if (State.Values.Count == 0 && Identifier != "minecraft:grass_path") {
            if (type?.Solid != true) return 0;
            boxes[0] = new(0, 0, 0, 1, 1, 1);
            return 1;
        }

        if (BlockPalette.IsSlab(Identifier)) {
            bool upper = State.Values.GetValueOrDefault("minecraft:vertical_half") is "top";
            boxes[0] = new(0, upper ? 0.5f : 0, 0, 1, upper ? 1 : 0.5f, 1);
            return 1;
        }

        if (State.Values.GetValueOrDefault("weirdo_direction") is int stair &&
            (uint)stair < 4 && State.Values.GetValueOrDefault("upside_down_bit") is bool inverted) {
            boxes[0] = new(0, inverted ? 0.5f : 0, 0, 1, inverted ? 1 : 0.5f, 1);
            int dx = BlockDirections.StairOffsetXByDirection[stair];
            int dz = BlockDirections.StairOffsetZByDirection[stair];
            string corner = State.Values.GetValueOrDefault("minecraft:corner") as string ?? "none";
            int count = 1;
            for (int x = 0; x < 2; x++) {
                for (int z = 0; z < 2; z++) {
                    int quarterX = x * 2 - 1;
                    int quarterZ = z * 2 - 1;
                    bool front = quarterX * dx + quarterZ * dz > 0;
                    bool left = quarterX * dz - quarterZ * dx > 0;
                    bool raised = front;
                    if (corner == "outer_left") raised = front && left;
                    else if (corner == "outer_right") raised = front && !left;
                    else if (corner == "inner_left") raised = front || left;
                    else if (corner == "inner_right") raised = front || !left;

                    if (raised)
                        boxes[count++] = new(x * 0.5f, inverted ? 0 : 0.5f, z * 0.5f,
                            (x + 1) * 0.5f, inverted ? 0.5f : 1, (z + 1) * 0.5f);
                }
            }

            return count;
        }

        if (Identifier is "minecraft:farmland" or "minecraft:grass_path") {
            boxes[0] = new(0, 0, 0, 1, 15f / 16, 1);
            return 1;
        }

        if (Identifier == "minecraft:snow_layer" && State.Values.GetValueOrDefault("height") is int snow) {
            if (snow == 0) return 0;
            boxes[0] = new(0, 0, 0, 1, snow / 8f, 1);
            return 1;
        }

        if (BlockPalette.IsFenceGate(Identifier)) {
            if (State.Values.GetValueOrDefault("open_bit") is true) return 0;
            string direction = State.Values.GetValueOrDefault("minecraft:cardinal_direction") as string ?? "south";
            bool alongX = BlockDirections.OffsetByCardinalDirection[direction].Z != 0;
            boxes[0] = alongX ? new(0, 0, 0.375f, 1, 1.5f, 0.625f) : new(0.375f, 0, 0, 0.625f, 1.5f, 1);
            return 1;
        }

        bool fence = BlockPalette.IsFence(Identifier);
        if (fence || Identifier.EndsWith("_pane", StringComparison.Ordinal) || Identifier == "minecraft:iron_bars") {
            float min = fence ? 0.375f : 0.4375f;
            float max = 1 - min;
            float height = fence ? 1.5f : 1;
            boxes[0] = new(min, 0, min, max, height, max);
            int count = 1;
            foreach ((string state, int dx, int dz) in BlockDirections.Connections) {
                if (State.Values.GetValueOrDefault(state) is not true) continue;
                boxes[count++] = new(dx < 0 ? 0 : min, 0, dz < 0 ? 0 : min,
                    dx > 0 ? 1 : max, height, dz > 0 ? 1 : max);
            }

            return count;
        }

        if (BlockPalette.IsTrapdoor(Identifier)) {
            if (State.Values.GetValueOrDefault("open_bit") is not true) {
                bool upper = State.Values.GetValueOrDefault("upside_down_bit") is true;
                boxes[0] = new(0, upper ? 0.8175f : 0, 0, 1, upper ? 1 : 0.1825f, 1);
            } else {
                int direction = State.Values.GetValueOrDefault("direction") is int facing ? facing : 0;
                (float minX, float minZ, float maxX, float maxZ) = BlockDirections.TrapdoorBounds[direction & 3];
                boxes[0] = new(minX, 0, minZ, maxX, 1, maxZ);
            }
            return 1;
        }

        if (BlockPalette.IsDoor(Identifier)) {
            int direction = State.Values.GetValueOrDefault("minecraft:cardinal_direction") is string facing
                ? Math.Max(0, Array.IndexOf(BlockDirections.DoorDirection, facing)) : 0;
            if (State.Values.GetValueOrDefault("open_bit") is true)
                direction = (direction + (State.Values.GetValueOrDefault("door_hinge_bit") is true ? 3 : 1)) & 3;
            (float minX, float minZ, float maxX, float maxZ) = BlockDirections.DoorBounds[direction];
            boxes[0] = new(minX, 0, minZ, maxX, 1, maxZ);
            return 1;
        }

        if (type?.Solid != true) return 0;

        boxes[0] = new(0, 0, 0, 1, 1, 1);
        return 1;
    }

    internal static int CalculateHash(string identifier, BlockState state) {
        CompoundTag values = new();
        foreach ((string name, object value) in state.Values.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            values.Add(name, value switch {
                bool bit => new ByteTag { Value = bit ? (byte)1 : (byte)0 },
                int number => new IntTag { Value = number },
                string text => new StringTag { Value = text },
                _ => throw new ArgumentException("Block states must contain bool, int or string values.", nameof(state))
            });

        CompoundTag tag = new();
        tag.Add("name", new StringTag { Value = identifier });
        tag.Add("states", values);

        using BinaryStream stream = BinaryStream.Rent(tag.GetSize());
        BinaryWriter writer = stream.GetWriter();

        BasaltBE.Nbt.Nbt.Write(tag, ref writer);

        uint hash = 2166136261;
        foreach (byte value in stream.Buffer.Span[..stream.Offset])
            hash = unchecked((hash ^ value) * 16777619);

        return unchecked((int)hash);
    }
}
