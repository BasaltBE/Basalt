using System.Buffers.Binary;
using System.Text;
using BasaltBE.Basalt.Profiling;
using BasaltBE.Basalt.Worlds.Providers.Types;
using BasaltBE.Basalt.Worlds.Dimensions.Chunks;
using LevelDB.Core.Api;
using LevelDB.Core.Db;
using LevelDB.Core.Util;
using LevelDB.MCPE;
using LevelDB.Platform;

namespace BasaltBE.Basalt.Worlds.Providers;

public sealed class LevelDbProvider : IWorldProvider, IWorldDataProvider, IEntityProvider {
    private const int MinimumSubChunkY = -32;
    private const int SubChunkCount = 64;
    private const byte BedrockChunkVersion = ModernChunkDecoder.Version;
    private static readonly byte[] DimensionKeyPrefix = "BasaltBE.Dimension."u8.ToArray();
    private static readonly byte[] ActorCounterKey = "ActorIdCounter"u8.ToArray();
    private static readonly byte[] LegacyWorldDataKey = "BasaltBE.WorldData"u8.ToArray();
    private static readonly byte[] FinalizedChunkData = [2, 0, 0, 0];
    private static readonly byte[] ChunkMetadataHash = [0xA4, 0x10, 0xCE, 0xC8, 0x86, 0xD7, 0x1C, 0x4F];
    private static readonly byte[] ChunkBlendingData = [0, 11];
    private static readonly byte[] ChunkActorDigestVersion = [0];
    private static readonly byte[] ChunkVersionData = [BedrockChunkVersion];
    private static readonly ChunkStorageType[] RequiredChunkTypes = [
        ChunkStorageType.Data3D,
        ChunkStorageType.Version,
        ChunkStorageType.FinalizedState,
        ChunkStorageType.MetadataHash,
        ChunkStorageType.BlendingData,
        ChunkStorageType.ActorDigestVersion,
        ChunkStorageType.Data2D
    ];
    private readonly IDB database;
    private readonly ReadOptions readOptions = new();
    private readonly WriteOptions writeOptions = new() { Sync = true };
    private readonly string levelDatPath;
    private int levelDatVersion = 10;

    private byte[] keyBuffer = new byte[64];
    private readonly byte[] actorKeyBuffer = new byte["actorprefix"u8.Length + sizeof(long)];
    private readonly ChunkStorageEntry[] chunkEntries = new ChunkStorageEntry[SubChunkCount + RequiredChunkTypes.Length + 2];

    public string Identifier => "leveldb";
    public string DatabasePath { get; }

    public LevelDbProvider(string path) {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        DatabasePath = Path.GetFullPath(path);
        Directory.CreateDirectory(DatabasePath);
        levelDatPath = Path.Combine(Directory.GetParent(DatabasePath)!.FullName, "level.dat");

        Options options = McpeOptions.Create(new Options { CreateIfMissing = true });
        IDB? opened;
        using (Profiler.Zone("LevelDB.Open"))
            DB.Open(options, DatabasePath, out opened).ThrowIfNotOk();
        database = opened ?? throw new InvalidOperationException($"Could not open LevelDB database at '{DatabasePath}'.");
    }

    public ChunkStorageEntry[]? ReadChunk(ChunkStorageKey key) {
        using ProfilerZone profile = Profiler.Zone("LevelDB.ReadChunk");
        try {
            Slice prefix = CreateKey(key);
            using IIterator iterator = database.NewIterator(readOptions);
            ReadOnlySpan<byte> prefixBytes = prefix.Span;
            int recordTypeOffset = prefixBytes.Length;
            bool hasVersion = false;
            bool legacy = false;
            bool hasTerrain = false;
            for (iterator.Seek(prefix); iterator.Valid; iterator.Next()) {
                ReadOnlySpan<byte> recordKey = iterator.Key.Span;
                if (!recordKey.StartsWith(prefixBytes)) break;
                if (recordKey.Length != recordTypeOffset + 1 && recordKey.Length != recordTypeOffset + 2) continue;

                ChunkStorageType type = (ChunkStorageType)recordKey[recordTypeOffset];
                sbyte subChunkY = 0;
                if (type == ChunkStorageType.SubChunk) {
                    if (recordKey.Length != recordTypeOffset + 2) continue;
                    subChunkY = unchecked((sbyte)recordKey[^1]);
                    if ((uint)(subChunkY - MinimumSubChunkY) >= SubChunkCount) continue;
                } else if (recordKey.Length != recordTypeOffset + 1) {
                    continue;
                }
                if (type == ChunkStorageType.Version) {
                    Slice version = iterator.Value;
                    if (version.Length != 1 || version.Span[0] != BedrockChunkVersion)
                        throw new InvalidDataException("The LevelDB chunk version is unsupported.");

                    hasVersion = true;
                } else if (type == ChunkStorageType.LegacyVersion) {
                    Slice version = iterator.Value;
                    legacy = version.Length == 1 && version.Span[0] == LegacyChunkDecoder.Version;
                    if (!hasVersion) {
                        if (!legacy) throw new InvalidDataException("The legacy LevelDB chunk version is unsupported.");
                        chunkEntries[Array.IndexOf(RequiredChunkTypes, ChunkStorageType.Version)] =
                            new(ChunkStorageType.Version, 0, version.ToArray());
                    }
                }

                hasTerrain |= type is ChunkStorageType.Data3D or ChunkStorageType.Data2D or ChunkStorageType.SubChunk;

                int slot = type switch {
                    ChunkStorageType.SubChunk => RequiredChunkTypes.Length + subChunkY - MinimumSubChunkY,
                    ChunkStorageType.BlockActor => RequiredChunkTypes.Length + SubChunkCount,
                    ChunkStorageType.PendingTicks => RequiredChunkTypes.Length + SubChunkCount + 1,
                    _ => Array.IndexOf(RequiredChunkTypes, type)
                };
                if (slot >= 0) chunkEntries[slot] = new(type, subChunkY, iterator.Value.ToArray());
            }
            iterator.Status.ThrowIfNotOk();
            if (!hasVersion && !legacy) {
                if (hasTerrain) throw new InvalidDataException("Stored terrain has no supported chunk version.");
                return null;
            }

            if (hasVersion) chunkEntries[Array.IndexOf(RequiredChunkTypes, ChunkStorageType.Data2D)] = default;
            int entryCount = 0;
            for (int slot = 0; slot < chunkEntries.Length; slot++) {
                if (chunkEntries[slot].Data is not null) chunkEntries[entryCount++] = chunkEntries[slot];
            }

            return chunkEntries.AsSpan(0, entryCount).ToArray();
        } finally {
            Array.Clear(chunkEntries);
        }
    }

    public void WriteChunks(ReadOnlySpan<ChunkStorageRecord> chunks) {
        if (chunks.IsEmpty) return;

        WriteBatch batch = new();
        Span<bool> presentTypes = stackalloc bool[byte.MaxValue + 1];
        foreach (ChunkStorageRecord chunk in chunks) {
            int prefixLength = CreateKey(chunk.Key).Length;
            presentTypes.Clear();
            ulong presentSubChunks = 0;
            foreach (ChunkStorageEntry entry in chunk.Entries) {
                presentTypes[(byte)entry.Type] = true;
                int index = entry.SubChunkY - MinimumSubChunkY;
                if (entry.Type == ChunkStorageType.SubChunk && (uint)index < SubChunkCount)
                    presentSubChunks |= 1UL << index;
            }

            if (!presentTypes[(byte)ChunkStorageType.Version])
                batch.Put(CreateRecordKey(prefixLength, ChunkStorageType.Version), new Slice(ChunkVersionData));
            if (!presentTypes[(byte)ChunkStorageType.FinalizedState])
                batch.Put(CreateRecordKey(prefixLength, ChunkStorageType.FinalizedState), new Slice(FinalizedChunkData));
            if (!presentTypes[(byte)ChunkStorageType.MetadataHash])
                batch.Put(CreateRecordKey(prefixLength, ChunkStorageType.MetadataHash), new Slice(ChunkMetadataHash));
            if (!presentTypes[(byte)ChunkStorageType.BlendingData])
                batch.Put(CreateRecordKey(prefixLength, ChunkStorageType.BlendingData), new Slice(ChunkBlendingData));
            if (!presentTypes[(byte)ChunkStorageType.ActorDigestVersion])
                batch.Put(CreateRecordKey(prefixLength, ChunkStorageType.ActorDigestVersion), new Slice(ChunkActorDigestVersion));
            if (!presentTypes[(byte)ChunkStorageType.BlockActor]) batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.BlockActor));
            if (!presentTypes[(byte)ChunkStorageType.PendingTicks]) batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.PendingTicks));

            for (int index = 0; index < SubChunkCount; index++) {
                if ((presentSubChunks & (1UL << index)) == 0)
                    batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.SubChunk, checked((sbyte)(MinimumSubChunkY + index))));
            }

            foreach (ChunkStorageEntry entry in chunk.Entries) {
                batch.Put(CreateRecordKey(prefixLength, entry.Type, entry.SubChunkY), new Slice(entry.Data));
            }
        }

        using (Profiler.Zone("LevelDB.Write"))
            database.Write(writeOptions, batch).ThrowIfNotOk();
    }

    public bool DeleteChunk(ChunkStorageKey key) {
        WriteBatch batch = new();
        byte[] actors = ReadActorDigest(key);
        for (int offset = 0; offset < actors.Length; offset += sizeof(long)) {
            long id = BinaryPrimitives.ReadInt64LittleEndian(actors.AsSpan(offset));
            batch.Delete(CreateActorKey(id));
        }

        batch.Delete(CreateDigestKey(key));
        int prefixLength = CreateKey(key).Length;
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.Data3D));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.Version));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.LegacyVersion));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.Data2D));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.FinalizedState));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.MetadataHash));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.BlendingData));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.ActorDigestVersion));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.BlockActor));
        batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.PendingTicks));
        for (int subChunkY = MinimumSubChunkY; subChunkY < MinimumSubChunkY + SubChunkCount; subChunkY++)
            batch.Delete(CreateRecordKey(prefixLength, ChunkStorageType.SubChunk, checked((sbyte)subChunkY)));
        using (Profiler.Zone("LevelDB.Write"))
            database.Write(writeOptions, batch).ThrowIfNotOk();
        return true;
    }

    public long ReserveEntityIds(long count) {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);

        long lastId = ReadEntityIdCounter();
        byte[] counter = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(counter, checked(lastId + count));
        using (Profiler.Zone("LevelDB.Put"))
            database.Put(writeOptions, new Slice(ActorCounterKey), new Slice(counter)).ThrowIfNotOk();
        return checked(lastId + 1);
    }

    private long ReadEntityIdCounter() {
        Slice counter;
        Status status;
        using (Profiler.Zone("LevelDB.Get"))
            status = database.Get(readOptions, new Slice(ActorCounterKey), out counter);
        if (!status.IsNotFound) {
            status.ThrowIfNotOk();
            byte[] bytes = counter.ToArray();
            if (bytes.Length != sizeof(long)) throw new InvalidDataException("Actor ID counter length is invalid.");

            long id = BinaryPrimitives.ReadInt64LittleEndian(bytes);
            if (id < 0) throw new InvalidDataException("Actor ID counter is invalid.");
            return id;
        }

        long lastId = 0;
        byte[] prefix = "actorprefix"u8.ToArray();
        using IIterator iterator = database.NewIterator(readOptions);
        iterator.Seek(new Slice(prefix));
        while (iterator.Valid) {
            byte[] key = iterator.Key.ToArray();
            if (!key.AsSpan().StartsWith(prefix)) break;
            if (key.Length != prefix.Length + sizeof(long)) throw new InvalidDataException("Actor storage key length is invalid.");

            long id = BinaryPrimitives.ReadInt64LittleEndian(key.AsSpan(prefix.Length));
            lastId = Math.Max(lastId, id);
            iterator.Next();
        }
        iterator.Status.ThrowIfNotOk();
        return lastId;
    }

    public EntityStorageRecord[] ReadEntities(ChunkStorageKey key) {
        byte[] ids = ReadActorDigest(key, WorldProviderService.MaximumChunkDataBytes);
        if (ids.Length == 0) return [];

        EntityStorageRecord[] records = new EntityStorageRecord[ids.Length / sizeof(long)];
        int count = 0;
        int totalBytes = 0;
        for (int offset = 0; offset < ids.Length; offset += sizeof(long)) {
            long id = BinaryPrimitives.ReadInt64LittleEndian(ids.AsSpan(offset));
            Slice data;
            Status status;
            using (Profiler.Zone("LevelDB.Get"))
                status = database.Get(readOptions, CreateActorKey(id), out data);
            if (status.IsNotFound) continue;
            status.ThrowIfNotOk();

            int length = data.Length;
            if (length > 1024 * 1024 || length > WorldProviderService.MaximumChunkDataBytes - totalBytes)
                throw new InvalidDataException("Stored actors exceed the chunk read limit.");

            totalBytes += length;
            records[count++] = new EntityStorageRecord(id, data.ToArray());
        }

        if (count != records.Length) Array.Resize(ref records, count);

        return records;
    }

    public void WriteEntities(ReadOnlySpan<EntityStorageChange> changes) {
        if (changes.IsEmpty) return;

        WriteBatch batch = new();
        Dictionary<ChunkStorageKey, HashSet<long>> digests = [];
        foreach (EntityStorageChange change in changes) {
            if ((change.Current is null) != (change.Data is null))
                throw new ArgumentException("Actor data and destination must both be present or absent.", nameof(changes));

            Slice actorKey = CreateActorKey(change.Id);
            if (change.Previous is null && change.Data is { } created) {
                Slice existing;
                Status status;
                using (Profiler.Zone("LevelDB.Get"))
                    status = database.Get(readOptions, actorKey, out existing);
                if (!status.IsNotFound) {
                    status.ThrowIfNotOk();
                    if (!existing.Span.SequenceEqual(created))
                        throw new InvalidDataException($"Actor storage identity {change.Id} is already in use.");
                }
            }

            if (change.Previous is { } previous) Digest(previous).Remove(change.Id);

            if (change.Current is { } current && change.Data is { } data) {
                Digest(current).Add(change.Id);
                batch.Put(actorKey, new Slice(data));
            } else {
                batch.Delete(actorKey);
            }
        }

        foreach ((ChunkStorageKey key, HashSet<long> ids) in digests) {
            Slice digestKey = CreateDigestKey(key);
            if (ids.Count == 0) {
                batch.Delete(digestKey);
                continue;
            }

            byte[] bytes = new byte[checked(ids.Count * sizeof(long))];
            int offset = 0;
            foreach (long id in ids) {
                BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset), id);
                offset += sizeof(long);
            }
            batch.Put(digestKey, new Slice(bytes));
        }

        using (Profiler.Zone("LevelDB.Write"))
            database.Write(writeOptions, batch).ThrowIfNotOk();

        HashSet<long> Digest(ChunkStorageKey key) {
            if (digests.TryGetValue(key, out HashSet<long>? ids)) return ids;

            byte[] bytes = ReadActorDigest(key, WorldProviderService.MaximumChunkDataBytes);
            ids = new HashSet<long>(bytes.Length / sizeof(long));
            for (int offset = 0; offset < bytes.Length; offset += sizeof(long))
                ids.Add(BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(offset)));
            digests.Add(key, ids);
            return ids;
        }
    }

    private byte[] ReadActorDigest(ChunkStorageKey key, int maximumBytes = int.MaxValue) {
        Slice digest;
        Status status;
        using (Profiler.Zone("LevelDB.Get"))
            status = database.Get(readOptions, CreateDigestKey(key), out digest);
        if (status.IsNotFound) return [];

        status.ThrowIfNotOk();
        byte[] bytes = digest.ToArray();
        if (bytes.Length % sizeof(long) != 0 || bytes.Length > maximumBytes)
            throw new InvalidDataException("Actor digest length is invalid.");
        return bytes;
    }

    private Slice CreateActorKey(long id) {
        ReadOnlySpan<byte> prefix = "actorprefix"u8;
        prefix.CopyTo(actorKeyBuffer);
        BinaryPrimitives.WriteInt64LittleEndian(actorKeyBuffer.AsSpan(prefix.Length), id);
        return new Slice(actorKeyBuffer);
    }

    private Slice CreateDigestKey(ChunkStorageKey chunk) {
        ReadOnlySpan<byte> prefix = "digp"u8;
        Slice chunkKey = CreateKey(chunk);
        int length = prefix.Length + chunkKey.Length;
        if (length > keyBuffer.Length) Array.Resize(ref keyBuffer, length);

        chunkKey.Span.CopyTo(keyBuffer.AsSpan(prefix.Length));
        prefix.CopyTo(keyBuffer);
        return new Slice(keyBuffer, 0, length);
    }

    public byte[]? ReadWorldData() {
        string path = File.Exists(levelDatPath) ? levelDatPath : levelDatPath + "_old";
        if (!File.Exists(path)) {
            Slice legacyData;
            Status status;
            using (Profiler.Zone("LevelDB.Get"))
                status = database.Get(readOptions, new Slice(LegacyWorldDataKey), out legacyData);
            if (status.IsNotFound) return null;

            status.ThrowIfNotOk();
            return legacyData.ToArray();
        }

        byte[] file = File.ReadAllBytes(path);
        if (file.Length < 8) throw new InvalidDataException("The level.dat header is incomplete.");

        levelDatVersion = BinaryPrimitives.ReadInt32LittleEndian(file);
        int dataLength = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(sizeof(int)));
        if (levelDatVersion < 1 || dataLength != file.Length - 8)
            throw new InvalidDataException("The level.dat header or payload length is invalid.");

        return file.AsSpan(8).ToArray();
    }

    public void WriteWorldData(ReadOnlySpan<byte> data) {
        byte[] file = new byte[checked(sizeof(int) * 2 + data.Length)];
        BinaryPrimitives.WriteInt32LittleEndian(file, levelDatVersion);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(sizeof(int)), data.Length);
        data.CopyTo(file.AsSpan(sizeof(int) * 2));

        string temporaryPath = levelDatPath + "_new";
        string oldPath = levelDatPath + "_old";
        File.WriteAllBytes(temporaryPath, file);
        if (File.Exists(oldPath)) File.Delete(oldPath);
        if (File.Exists(levelDatPath)) File.Move(levelDatPath, oldPath);
        File.Move(temporaryPath, levelDatPath);

        WriteBatch batch = new();
        batch.Delete(new Slice(LegacyWorldDataKey));
        using (Profiler.Zone("LevelDB.Write"))
            database.Write(writeOptions, batch).ThrowIfNotOk();
    }

    public void Flush() { }

    public void Dispose() {
        using ProfilerZone zone = Profiler.Zone("LevelDB.Dispose");
        database.Dispose();
    }

    private Slice CreateKey(ChunkStorageKey key) {
        int dimension = (int)key.DimensionType;
        int identifierLength = key.PrimaryStorageDimension ? 0 : Encoding.UTF8.GetByteCount(key.DimensionIdentifier);
        if (identifierLength > ushort.MaxValue)
            throw new InvalidDataException("Dimension identifiers cannot exceed 65535 UTF-8 bytes.");

        int length = 2 * sizeof(int);
        if (!key.PrimaryStorageDimension) length += DimensionKeyPrefix.Length + sizeof(int) + sizeof(ushort) + identifierLength;
        else if (dimension != 0) length += sizeof(int);
        if (length + 2 > keyBuffer.Length) Array.Resize(ref keyBuffer, length + 2);

        Span<byte> data = keyBuffer.AsSpan(0, length);
        int offset = 0;
        if (!key.PrimaryStorageDimension) {
            DimensionKeyPrefix.CopyTo(data);
            offset += DimensionKeyPrefix.Length;
            BinaryPrimitives.WriteInt32LittleEndian(data[offset..], dimension);
            offset += sizeof(int);
            BinaryPrimitives.WriteUInt16LittleEndian(data[offset..], (ushort)identifierLength);
            offset += sizeof(ushort);
            offset += Encoding.UTF8.GetBytes(key.DimensionIdentifier.AsSpan(), data[offset..]);
        }

        BinaryPrimitives.WriteInt32LittleEndian(data[offset..], key.X);
        offset += sizeof(int);
        BinaryPrimitives.WriteInt32LittleEndian(data[offset..], key.Z);
        offset += sizeof(int);
        if (key.PrimaryStorageDimension && dimension != 0) {
            BinaryPrimitives.WriteInt32LittleEndian(data[offset..], dimension);
            offset += sizeof(int);
        }
        return new Slice(keyBuffer, 0, length);
    }

    private Slice CreateRecordKey(int prefixLength, ChunkStorageType type, sbyte subChunkY = 0) {
        keyBuffer[prefixLength++] = (byte)type;
        if (type == ChunkStorageType.SubChunk) keyBuffer[prefixLength++] = unchecked((byte)subChunkY);
        return new Slice(keyBuffer, 0, prefixLength);
    }
}
