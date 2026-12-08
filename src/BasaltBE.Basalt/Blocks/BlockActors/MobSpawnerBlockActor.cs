using BasaltBE.Basalt.Blocks.BlockActors.Types;
using BasaltBE.Basalt.Blocks.Types;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Items;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Blocks.BlockActors;

public class MobSpawnerBlockActor : BlockActor {
    private readonly EntityType? fixedType;
    private readonly short fixedPlayerRange;

    public MobSpawnerBlockActor(BlockActorContext context) : this(context, null, 16) { }

    protected MobSpawnerBlockActor(BlockActorContext context, EntityType? fixedType, short playerRange) : base(context) {
        this.fixedType = fixedType;
        fixedPlayerRange = playerRange;
        requiredPlayerRange = playerRange;
        entityType = fixedType;
        entityIdentifier = fixedType?.Identifier ?? string.Empty;
    }
    public override string ActorIdentifier => "MobSpawner";

    private const short InitialDelay = 20;
    private short delay = InitialDelay;
    private short minSpawnDelay = 200;
    private short maxSpawnDelay = 800;
    private short spawnCount = 4;
    private short maxNearbyEntities = 6;
    private short requiredPlayerRange = 16;
    private short spawnRange = 4;
    private float displayWidth = 0.8f;
    private float displayHeight = 1.8f;
    private float displayScale = 1f;
    private int blockEntityVersion;
    private string entityIdentifier = string.Empty;
    private EntityType? entityType;

    public override void OnRead(CompoundTag nbt) {
        entityIdentifier = nbt.Get<StringTag>("EntityIdentifier")?.Value ?? string.Empty;
        entityType = fixedType ?? EntityPalette.Find(entityIdentifier);
        if (fixedType is not null) entityIdentifier = fixedType.Identifier;

        delay = Math.Max((short)-1, nbt.Get<ShortTag>("Delay")?.Value ?? InitialDelay);
        minSpawnDelay = Math.Max((short)1, nbt.Get<ShortTag>("MinSpawnDelay")?.Value ?? 200);
        maxSpawnDelay = Math.Max(minSpawnDelay, nbt.Get<ShortTag>("MaxSpawnDelay")?.Value ?? 800);
        spawnCount = Math.Clamp(nbt.Get<ShortTag>("SpawnCount")?.Value ?? 4, (short)0, (short)64);
        maxNearbyEntities = Math.Max((short)0, nbt.Get<ShortTag>("MaxNearbyEntities")?.Value ?? 6);
        requiredPlayerRange = fixedType is null
            ? Math.Max((short)0, nbt.Get<ShortTag>("RequiredPlayerRange")?.Value ?? fixedPlayerRange)
            : fixedPlayerRange;

        spawnRange = Math.Clamp(nbt.Get<ShortTag>("SpawnRange")?.Value ?? 4, (short)0, (short)32);
        displayWidth = DisplaySize(nbt, "DisplayEntityWidth", 0.8f);
        displayHeight = DisplaySize(nbt, "DisplayEntityHeight", 1.8f);
        displayScale = DisplaySize(nbt, "DisplayEntityScale", 1f);
        blockEntityVersion = nbt.Get<IntTag>("BlockEntityVersion")?.Value ?? 0;
    }

    public override void OnWrite(CompoundTag nbt) {
        nbt.Add("BlockEntityVersion", new IntTag { Value = blockEntityVersion });
        nbt.Add("EntityIdentifier", new StringTag { Value = entityIdentifier });
        nbt.Add("Delay", new ShortTag { Value = delay });
        nbt.Add("MinSpawnDelay", new ShortTag { Value = minSpawnDelay });
        nbt.Add("MaxSpawnDelay", new ShortTag { Value = maxSpawnDelay });
        nbt.Add("SpawnCount", new ShortTag { Value = spawnCount });
        nbt.Add("MaxNearbyEntities", new ShortTag { Value = maxNearbyEntities });
        nbt.Add("RequiredPlayerRange", new ShortTag { Value = requiredPlayerRange });
        nbt.Add("SpawnRange", new ShortTag { Value = spawnRange });
        nbt.Add("DisplayEntityWidth", new FloatTag { Value = displayWidth });
        nbt.Add("DisplayEntityHeight", new FloatTag { Value = displayHeight });
        nbt.Add("DisplayEntityScale", new FloatTag { Value = displayScale });
    }

    public override void OnPlace(ItemStack? item, byte face) {
        if (item?.Nbt is { } data) OnRead(data);
    }

    internal bool Configurable => fixedType is null;

    public virtual bool CanSetSpawnType(Player player, EntityType type) => true;

    protected virtual short ConfigurationDelay => InitialDelay;

    internal void SetSpawnType(EntityType type) {
        entityIdentifier = type.Identifier;
        entityType = type;
        delay = ConfigurationDelay;
        Update();
    }

    public override void Tick() {
        if (entityType is not { } type || spawnCount == 0 || maxNearbyEntities == 0 ||
            type.Identifier == "minecraft:player" || type.Summonable == false ||
            (Dimension.Difficulty == Difficulty.Peaceful && Array.IndexOf(type.Families, "monster") >= 0))
            return;

        float centerX = Position.X + 0.5f;
        float centerY = Position.Y + 0.5f;
        float centerZ = Position.Z + 0.5f;
        bool active = false;
        foreach (Player player in Dimension.GetPlayers()) {
            if (!player.Spawned || player.Dead || player.Disposed || player.GameType == GameType.Spectator) continue;

            float dx = player.Position.X - centerX;
            float dy = player.Position.Y - centerY;
            float dz = player.Position.Z - centerZ;
            if (dx * dx + dy * dy + dz * dz > requiredPlayerRange * requiredPlayerRange) continue;

            active = true;
            break;
        }

        if (!active) return;
        if (delay > 0) {
            delay--;
            return;
        }
        if (delay < 0) {
            ResetDelay();
            return;
        }

        if (SpawnStackedMobs(type, spawnCount)) {
            ResetDelay();
            return;
        }

        int nearby = 0;
        int range = spawnRange + 1;
        for (int chunkX = (Position.X - range) >> 4; chunkX <= (Position.X + range) >> 4; chunkX++) {
            for (int chunkZ = (Position.Z - range) >> 4; chunkZ <= (Position.Z + range) >> 4; chunkZ++) {
                foreach (Entity entity in Dimension.EntityIndex.GetChunkEntities(chunkX, chunkZ)) {
                    if (entity.Dead || entity.Type != type ||
                        MathF.Abs(entity.Position.X - centerX) > range ||
                        MathF.Abs(entity.Position.Y - centerY) > range ||
                        MathF.Abs(entity.Position.Z - centerZ) > range)
                        continue;

                    if (++nearby < maxNearbyEntities) continue;
                    ResetDelay();
                    return;
                }
            }
        }

        var collision = type.PropertiesPayload?.Components.CollisionBox;
        float width = collision?.Width is double w && w is > 0 and <= 64 ? (float)w : 0.6f;
        float height = collision?.Height is double h && h is > 0 and <= 64 ? (float)h : 1.8f;
        bool aquatic = Array.IndexOf(type.Families, "aquatic") >= 0;
        bool spawned = false;
        for (int attempt = 0; attempt < spawnCount && nearby < maxNearbyEntities; attempt++) {
            float x = centerX + (Random.Shared.NextSingle() - Random.Shared.NextSingle()) * spawnRange;
            int y = Position.Y + Random.Shared.Next(-1, 2);
            float z = centerZ + (Random.Shared.NextSingle() - Random.Shared.NextSingle()) * spawnRange;
            if (!FreeSpace(x, y, z, width, height, aquatic)) continue;

            Entity entity = new(type);
            entity.Position.X = x;
            entity.Position.Y = y;
            entity.Position.Z = z;
            entity.Rotation.Y = Random.Shared.NextSingle() * 360;
            entity.Spawn(Dimension);
            nearby++;
            spawned = true;
        }

        if (spawned) ResetDelay();
    }

    protected virtual bool SpawnStackedMobs(EntityType type, int count) => false;

    protected bool FreeSpace(float x, int y, float z, float width, float height, bool aquatic) {
        if (y < Dimension.MinimumY || y + height > Dimension.MaximumY + 1) return false;
        if (aquatic) {
            BlockPermutation? center = Dimension.GetLoadedPermutation((int)MathF.Floor(x), y, (int)MathF.Floor(z));
            if (center is null || (center.GetCollisionInfo().Flags & BlockCollisionFlags.Water) == 0)
                return false;
        }

        float left = x - width * 0.5f;
        float right = x + width * 0.5f;
        float front = z - width * 0.5f;
        float back = z + width * 0.5f;
        for (int bx = (int)MathF.Floor(left); bx < right; bx++) {
            for (int bz = (int)MathF.Floor(front); bz < back; bz++) {
                for (int by = y; by < y + height; by++) {
                    BlockPermutation? block = Dimension.GetLoadedPermutation(bx, by, bz);
                    if (block is null) return false;

                    CachedCollision info = block.GetCollisionInfo();
                    BlockCollisionFlags flags = info.Flags;
                    if ((flags & (BlockCollisionFlags.Lava | BlockCollisionFlags.Fire)) != 0 ||
                        (!aquatic && (flags & BlockCollisionFlags.Water) != 0))
                        return false;
                    if ((flags & BlockCollisionFlags.Empty) != 0) continue;

                    BlockCollisionBox[] boxes = info.Boxes;
                    for (int i = 0; i < boxes.Length; i++) {
                        BlockCollisionBox box = boxes[i];
                        if (bx + box.MaxX > left && bx + box.MinX < right &&
                            by + box.MaxY > y && by + box.MinY < y + height &&
                            bz + box.MaxZ > front && bz + box.MinZ < back)
                            return false;
                    }
                }
            }
        }

        return true;
    }

    protected virtual void ResetDelay() =>
        SetDelay((short)(maxSpawnDelay > minSpawnDelay ? Random.Shared.Next(minSpawnDelay, maxSpawnDelay) : minSpawnDelay));

    protected void SetDelay(short value) {
        delay = value;
        if (Nbt.Get<ShortTag>("Delay") is { } tag) tag.Value = value;
        else Nbt.Add("Delay", new ShortTag { Value = value });
        MarkDirty();
    }

    private static float DisplaySize(CompoundTag nbt, string name, float fallback) =>
        nbt.Get<FloatTag>(name)?.Value is float value && float.IsFinite(value) && value > 0 ? value : fallback;
}
