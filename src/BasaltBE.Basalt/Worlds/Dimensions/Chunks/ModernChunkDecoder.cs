using BinaryReader = Basalt.Binary.BinaryReader;

namespace BasaltBE.Basalt.Worlds.Dimensions.Chunks;

internal static class ModernChunkDecoder {
    internal const byte Version = 42;

    internal static byte[]? DecodeBiomes(Chunk chunk, ReadOnlySpan<byte> data, int minimumSubChunkY, int subChunkCount) {
        int dataOffset = 0;
        BinaryReader dataReader = new(data, ref dataOffset);
        if (dataReader.Remaining < 512) throw new InvalidDataException("The LevelDB chunk heightmap is incomplete.");
        dataReader.Offset += 512;
        for (int subChunkY = minimumSubChunkY; subChunkY < minimumSubChunkY + subChunkCount; subChunkY++) {
            byte header = dataReader.ReadUInt8();
            if ((header >> 1) == 127) continue;
            dataReader.Offset--;
            SubChunk? subChunk = chunk.GetSubChunk(subChunkY);
            BiomeStorage? biomes = BiomeStorage.Deserialize(ref dataReader, ChunkSerializationMode.LevelDb, subChunk is not null);
            if (subChunk is not null) {
                subChunk.Biomes = biomes!;
            } else if (biomes is { Empty: false }) {
                chunk.GetOrCreateSubChunk(subChunkY).Biomes = biomes;
            }
        }
        if (dataReader.Remaining > 0) {
            int upperOffset = dataReader.Offset;
            byte header = dataReader.ReadUInt8();
            if ((header >> 1) != 127) {
                dataReader.Offset--;
                BiomeStorage.Deserialize(ref dataReader, ChunkSerializationMode.LevelDb, false);
            }
            if (dataReader.Remaining != 0) throw new InvalidDataException("The LevelDB biome record has trailing data.");
            return data[upperOffset..].ToArray();
        }

        return null;
    }
}
