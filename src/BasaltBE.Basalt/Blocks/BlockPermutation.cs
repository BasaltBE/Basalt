using System.Text.Json.Serialization;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using Basalt.Binary;
using BasaltBE.Nbt.Types;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Basalt.Blocks;

public sealed class BlockPermutation {
    private const int MaxCollisionBoxes = 5;
    private const byte FlagUnset = 0;
    private const byte FlagFalse = 1;
    private const byte FlagTrue = 2;
    private const int ProducerUnset = -2;
    private const int ProducerNone = -1;
    private const float DefaultSurfaceFriction = 0.6f;
    private const float MaximumSurfaceFriction = 0.99f;
    private const float SafeFloorTopEpsilon = 0.001f;
    private const uint FnvOffsetBasis = 2166136261u;
    private const uint FnvPrime = 16777619u;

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

    [JsonIgnore]
    private byte solidFlag;

    [JsonIgnore]
    private byte redstoneSourceFlag;

    [JsonIgnore]
    private int redstoneProducerPower = ProducerUnset;

    internal byte[] GetLevelDbNbt() {
        if (levelDbNbt is { } cached) {
            return cached;
        }

        CompoundTag tag = BlockStorage.CreatePermutationTag(this);
        byte[] encoded = new byte[tag.GetSize(Options.LittleEndian)];
        int offset = 0;
        BasaltBE.Nbt.Nbt.Write(tag, encoded, ref offset, Options.LittleEndian);

        if (CanCache()) {
            levelDbNbt = encoded;
        }

        return encoded;
    }

    internal bool BlocksHeight() {
        byte cached = blocksHeightFlag;
        if (cached != FlagUnset) {
            return cached == FlagTrue;
        }

        bool blocks = BlockPalette.FindType(Identifier) is { Opacity: > 0 } or { Solid: true } or { Liquid: true };
        if (CanCache()) {
            blocksHeightFlag = blocks ? FlagTrue : FlagFalse;
        }

        return blocks;
    }

    internal bool HasRandomTicks() {
        byte cached = randomTickFlag;
        if (cached != FlagUnset) {
            return cached == FlagTrue;
        }

        bool randomTicks = BlockPalette.HasRandomTicks(Identifier);
        if (BlockPalette.Frozen) {
            randomTickFlag = randomTicks ? FlagTrue : FlagFalse;
        }

        return randomTicks;
    }

    internal bool IsSolid() {
        byte cached = solidFlag;
        if (cached != FlagUnset) return cached == FlagTrue;

        bool solid = BlockPalette.FindType(Identifier)?.Solid == true;
        if (CanCache()) solidFlag = solid ? FlagTrue : FlagFalse;
        return solid;
    }

    internal bool HasRedstoneProducer() => GetCachedRedstoneProducerPower() >= 0;

    internal int GetRedstoneProducerPower() {
        int power = GetCachedRedstoneProducerPower();
        return power > 0 ? power : 0;
    }

    internal bool CanOutputRedstonePower() {
        byte cached = redstoneSourceFlag;
        if (cached != FlagUnset) return cached == FlagTrue;

        bool canOutput = Identifier is
            "minecraft:lever" or "minecraft:lightning_rod" or "minecraft:redstone_wire" or
            "minecraft:daylight_detector" or "minecraft:daylight_detector_inverted" or
            "minecraft:redstone_torch" or "minecraft:powered_repeater" or "minecraft:observer" or
            "minecraft:powered_comparator" or "minecraft:unpowered_comparator" ||
            State.Values.GetValueOrDefault("button_pressed_bit") is true ||
            GetRedstoneProducerPower() > 0;
        if (CanCache()) redstoneSourceFlag = canOutput ? FlagTrue : FlagFalse;
        return canOutput;
    }

    private int GetCachedRedstoneProducerPower() {
        int cached = redstoneProducerPower;
        if (cached != ProducerUnset) return cached;

        int power = BlockPalette.FindType(Identifier)?.Components.RedstoneProducer is { } producer
            ? Math.Max(0, producer.Power)
            : ProducerNone;
        if (CanCache()) redstoneProducerPower = power;
        return power;
    }

    internal CachedCollision GetCollisionInfo() {
        if (collisionCache is { } cached) {
            return cached;
        }

        CachedCollision info = ComputeCollisionInfo();
        if (CanCache()) {
            collisionCache = info;
        }

        return info;
    }

    internal float GetSurfaceFriction() => GetCollisionInfo().SurfaceFriction;

    internal bool IsFluidOrFire() => (GetCollisionInfo().Flags & BlockCollisionFlags.FluidOrFire) != 0;

    public int GetCollisionBoxes(Span<BlockCollisionBox> boxes) {
        if (boxes.Length < MaxCollisionBoxes) {
            throw new ArgumentException("Collision queries require space for five boxes.", nameof(boxes));
        }

        BlockCollisionBox[] cached = GetCollisionInfo().Boxes;
        if (cached.Length == 0) {
            return 0;
        }

        if (cached.Length == 1) {
            boxes[0] = cached[0];
            return 1;
        }

        cached.AsSpan().CopyTo(boxes);
        return cached.Length;
    }

    internal static int CalculateHash(string identifier, BlockState state) {
        CompoundTag values = new();
        foreach ((string name, object value) in state.Values.OrderBy(entry => entry.Key, StringComparer.Ordinal)) {
            values.Add(name, CreateStateValueTag(value));
        }

        CompoundTag tag = new CompoundTag()
            .Add("name", new StringTag { Value = identifier })
            .Add("states", values);

        using BinaryStream stream = BinaryStream.Rent(tag.GetSize());
        BinaryWriter writer = stream.GetWriter();
        BasaltBE.Nbt.Nbt.Write(tag, ref writer);

        uint hash = FnvOffsetBasis;
        foreach (byte value in stream.Buffer.Span[..stream.Offset]) {
            hash = unchecked((hash ^ value) * FnvPrime);
        }

        return unchecked((int)hash);
    }

    private bool CanCache() {
        return BlockPalette.Frozen || !BlockPalette.IsCustomBlock(Identifier);
    }

    private CachedCollision ComputeCollisionInfo() {
        Span<BlockCollisionBox> buffer = stackalloc BlockCollisionBox[MaxCollisionBoxes];
        BlockType? type = BlockPalette.FindType(Identifier);
        int count = ComputeCollisionBoxes(buffer, type);

        BlockCollisionBox[] boxes = CreateCachedBoxes(buffer[..count], out BlockCollisionFlags flags);
        flags |= GetHazardFlags();

        if (HasSafeFloor(buffer[..count])) {
            flags |= BlockCollisionFlags.SafeFloor;
        }

        bool solid = type?.Solid == true;
        float surfaceFriction = GetSurfaceFriction(type, solid);
        ComputeFluidSurface(flags, out float fluidSurfaceHeight, out bool fluidFalling);

        return new CachedCollision(boxes, flags, surfaceFriction, solid, fluidSurfaceHeight, fluidFalling);
    }

    private static BlockCollisionBox[] CreateCachedBoxes(
        ReadOnlySpan<BlockCollisionBox> boxes,
        out BlockCollisionFlags shapeFlag
    ) {
        if (boxes.IsEmpty) {
            shapeFlag = BlockCollisionFlags.Empty;
            return [];
        }

        if (boxes.Length == 1 && boxes[0] is { MinX: 0, MinY: 0, MinZ: 0, MaxX: 1, MaxY: 1, MaxZ: 1 }) {
            shapeFlag = BlockCollisionFlags.FullCube;
            return CachedCollision.FullCubeBoxes;
        }

        shapeFlag = BlockCollisionFlags.None;
        return boxes.ToArray();
    }

    private BlockCollisionFlags GetHazardFlags() {
        return Identifier switch {
            "minecraft:water" or "minecraft:flowing_water" =>
                BlockCollisionFlags.Water | BlockCollisionFlags.PathBodyHazard,
            "minecraft:lava" or "minecraft:flowing_lava" =>
                BlockCollisionFlags.Lava | BlockCollisionFlags.PathBodyHazard,
            "minecraft:fire" =>
                BlockCollisionFlags.Fire | BlockCollisionFlags.PathBodyHazard,
            "minecraft:soul_fire" =>
                BlockCollisionFlags.Fire | BlockCollisionFlags.SoulFire | BlockCollisionFlags.PathBodyHazard,
            "minecraft:magma" or "minecraft:cactus" =>
                BlockCollisionFlags.PathBodyHazard,
            _ => BlockCollisionFlags.None
        };
    }

    private bool HasSafeFloor(ReadOnlySpan<BlockCollisionBox> boxes) {
        bool unsafeFloor = Identifier is
            "minecraft:magma" or
            "minecraft:fire" or
            "minecraft:soul_fire" or
            "minecraft:cactus";

        if (unsafeFloor) {
            return false;
        }

        foreach (BlockCollisionBox box in boxes) {
            bool reachesTop = box.MaxY >= 1f - SafeFloorTopEpsilon;
            bool coversCenter = 0.5f >= box.MinX && 0.5f <= box.MaxX && 0.5f >= box.MinZ && 0.5f <= box.MaxZ;
            if (reachesTop && coversCenter) {
                return true;
            }
        }

        return false;
    }

    private static float GetSurfaceFriction(BlockType? type, bool solid) {
        if (!solid || !float.IsFinite(type!.Friction)) {
            return DefaultSurfaceFriction;
        }

        return Math.Clamp(type.Friction, DefaultSurfaceFriction, MaximumSurfaceFriction);
    }

    private void ComputeFluidSurface(
        BlockCollisionFlags flags,
        out float surfaceHeight,
        out bool falling
    ) {
        if ((flags & (BlockCollisionFlags.Water | BlockCollisionFlags.Lava)) == 0) {
            surfaceHeight = 0;
            falling = false;
            return;
        }

        int depth = State.Values.GetValueOrDefault("liquid_depth") is int level ? level : 0;
        falling = depth >= 8;
        surfaceHeight = falling ? 8f / 9f : (8 - depth) / 9f;
    }

    private int ComputeCollisionBoxes(Span<BlockCollisionBox> boxes, BlockType? type) {
        if (IsAirOrFluid(Identifier)) {
            return 0;
        }

        if (type?.CollisionBoxes is { } customBoxes) {
            customBoxes.AsSpan().CopyTo(boxes);
            return customBoxes.Length;
        }

        if (Identifier is "minecraft:chest" or "minecraft:trapped_chest" or "minecraft:ender_chest") {
            boxes[0] = new BlockCollisionBox(1f / 16f, 0, 1f / 16f, 15f / 16f, 14f / 16f, 15f / 16f);
            return 1;
        }

        if (Identifier == "minecraft:hopper") {
            return WriteHopperBoxes(boxes);
        }

        if (State.Values.Count == 0 && Identifier != "minecraft:grass_path") {
            return WriteFullCubeIfSolid(boxes, type);
        }

        if (BlockPalette.IsSlab(Identifier)) {
            return WriteSlabBox(boxes);
        }

        if (State.Values.GetValueOrDefault("weirdo_direction") is int stairDirection &&
            (uint)stairDirection < 4 &&
            State.Values.GetValueOrDefault("upside_down_bit") is bool inverted) {
            return WriteStairBoxes(boxes, stairDirection, inverted);
        }

        if (Identifier is "minecraft:farmland" or "minecraft:grass_path") {
            boxes[0] = new BlockCollisionBox(0, 0, 0, 1, 15f / 16f, 1);
            return 1;
        }

        if (Identifier == "minecraft:snow_layer" && State.Values.GetValueOrDefault("height") is int snowHeight) {
            if (snowHeight == 0) {
                return 0;
            }

            boxes[0] = new BlockCollisionBox(0, 0, 0, 1, snowHeight / 8f, 1);
            return 1;
        }

        if (BlockPalette.IsFenceGate(Identifier)) {
            return WriteFenceGateBox(boxes);
        }

        bool isFence = BlockPalette.IsFence(Identifier);
        if (isFence || Identifier.EndsWith("_pane", StringComparison.Ordinal) || Identifier == "minecraft:iron_bars") {
            return WriteConnectedBoxes(boxes, isFence);
        }

        if (BlockPalette.IsTrapdoor(Identifier)) {
            return WriteTrapdoorBox(boxes);
        }

        if (BlockPalette.IsDoor(Identifier)) {
            return WriteDoorBox(boxes);
        }

        return WriteFullCubeIfSolid(boxes, type);
    }

    private static bool IsAirOrFluid(string identifier) {
        return identifier is
            "minecraft:air" or
            "minecraft:cave_air" or
            "minecraft:void_air" or
            "minecraft:water" or
            "minecraft:flowing_water" or
            "minecraft:lava" or
            "minecraft:flowing_lava";
    }

    private static int WriteFullCubeIfSolid(Span<BlockCollisionBox> boxes, BlockType? type) {
        if (type?.Solid != true) {
            return 0;
        }

        boxes[0] = new BlockCollisionBox(0, 0, 0, 1, 1, 1);
        return 1;
    }

    private static int WriteHopperBoxes(Span<BlockCollisionBox> boxes) {
        boxes[0] = new BlockCollisionBox(0.25f, 0, 0.25f, 0.75f, 0.625f, 0.75f);
        boxes[1] = new BlockCollisionBox(0, 0.625f, 0, 1, 1, 0.125f);
        boxes[2] = new BlockCollisionBox(0, 0.625f, 0.875f, 1, 1, 1);
        boxes[3] = new BlockCollisionBox(0, 0.625f, 0.125f, 0.125f, 1, 0.875f);
        boxes[4] = new BlockCollisionBox(0.875f, 0.625f, 0.125f, 1, 1, 0.875f);
        return 5;
    }

    private int WriteSlabBox(Span<BlockCollisionBox> boxes) {
        bool upper = State.Values.GetValueOrDefault("minecraft:vertical_half") is "top";
        float minY = upper ? 0.5f : 0f;
        float maxY = upper ? 1f : 0.5f;
        boxes[0] = new BlockCollisionBox(0, minY, 0, 1, maxY, 1);
        return 1;
    }

    private int WriteStairBoxes(Span<BlockCollisionBox> boxes, int direction, bool inverted) {
        float baseMinY = inverted ? 0.5f : 0f;
        float baseMaxY = inverted ? 1f : 0.5f;
        boxes[0] = new BlockCollisionBox(0, baseMinY, 0, 1, baseMaxY, 1);

        int dx = BlockDirections.StairOffsetXByDirection[direction];
        int dz = BlockDirections.StairOffsetZByDirection[direction];
        string corner = State.Values.GetValueOrDefault("minecraft:corner") as string ?? "none";

        float stepMinY = inverted ? 0f : 0.5f;
        float stepMaxY = inverted ? 0.5f : 1f;
        int count = 1;

        for (int x = 0; x < 2; x++) {
            for (int z = 0; z < 2; z++) {
                int quarterX = x * 2 - 1;
                int quarterZ = z * 2 - 1;
                bool front = quarterX * dx + quarterZ * dz > 0;
                bool left = quarterX * dz - quarterZ * dx > 0;

                bool raised = corner switch {
                    "outer_left" => front && left,
                    "outer_right" => front && !left,
                    "inner_left" => front || left,
                    "inner_right" => front || !left,
                    _ => front
                };

                if (raised) {
                    boxes[count++] = new BlockCollisionBox(
                        x * 0.5f,
                        stepMinY,
                        z * 0.5f,
                        (x + 1) * 0.5f,
                        stepMaxY,
                        (z + 1) * 0.5f
                    );
                }
            }
        }

        return count;
    }

    private int WriteFenceGateBox(Span<BlockCollisionBox> boxes) {
        if (State.Values.GetValueOrDefault("open_bit") is true) {
            return 0;
        }

        string direction = State.Values.GetValueOrDefault("minecraft:cardinal_direction") as string ?? "south";
        bool alongX = BlockDirections.OffsetByCardinalDirection[direction].Z != 0;

        boxes[0] = alongX
            ? new BlockCollisionBox(0, 0, 0.375f, 1, 1.5f, 0.625f)
            : new BlockCollisionBox(0.375f, 0, 0, 0.625f, 1.5f, 1);
        return 1;
    }

    private int WriteConnectedBoxes(Span<BlockCollisionBox> boxes, bool isFence) {
        float min = isFence ? 0.375f : 0.4375f;
        float max = 1f - min;
        float height = isFence ? 1.5f : 1f;

        boxes[0] = new BlockCollisionBox(min, 0, min, max, height, max);
        int count = 1;

        foreach ((string state, int dx, int dz) in BlockDirections.Connections) {
            if (State.Values.GetValueOrDefault(state) is not true) {
                continue;
            }

            float minX = dx < 0 ? 0f : min;
            float minZ = dz < 0 ? 0f : min;
            float maxX = dx > 0 ? 1f : max;
            float maxZ = dz > 0 ? 1f : max;
            boxes[count++] = new BlockCollisionBox(minX, 0, minZ, maxX, height, maxZ);
        }

        return count;
    }

    private int WriteTrapdoorBox(Span<BlockCollisionBox> boxes) {
        if (State.Values.GetValueOrDefault("open_bit") is not true) {
            bool upper = State.Values.GetValueOrDefault("upside_down_bit") is true;
            float minY = upper ? 0.8175f : 0f;
            float maxY = upper ? 1f : 0.1825f;
            boxes[0] = new BlockCollisionBox(0, minY, 0, 1, maxY, 1);
            return 1;
        }

        int direction = State.Values.GetValueOrDefault("direction") is int facing ? facing : 0;
        (float minX, float minZ, float maxX, float maxZ) = BlockDirections.TrapdoorBounds[direction & 3];
        boxes[0] = new BlockCollisionBox(minX, 0, minZ, maxX, 1, maxZ);
        return 1;
    }

    private int WriteDoorBox(Span<BlockCollisionBox> boxes) {
        int direction = State.Values.GetValueOrDefault("minecraft:cardinal_direction") is string facing
            ? Math.Max(0, Array.IndexOf(BlockDirections.DoorDirection, facing))
            : 0;

        if (State.Values.GetValueOrDefault("open_bit") is true) {
            int offset = State.Values.GetValueOrDefault("door_hinge_bit") is true ? 3 : 1;
            direction = (direction + offset) & 3;
        }

        (float minX, float minZ, float maxX, float maxZ) = BlockDirections.DoorBounds[direction];
        boxes[0] = new BlockCollisionBox(minX, 0, minZ, maxX, 1, maxZ);
        return 1;
    }

    private static Tag CreateStateValueTag(object value) {
        return value switch {
            bool bit => new ByteTag { Value = bit ? (byte)1 : (byte)0 },
            int number => new IntTag { Value = number },
            string text => new StringTag { Value = text },
            _ => throw new ArgumentException("Block states must contain bool, int or string values.", "state")
        };
    }
}
