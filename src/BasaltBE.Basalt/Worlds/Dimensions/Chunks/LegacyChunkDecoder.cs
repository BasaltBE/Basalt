namespace BasaltBE.Basalt.Worlds.Dimensions.Chunks;

internal static class LegacyChunkDecoder {
    internal const byte Version = 7;

    internal static void DecodeBiomes(Chunk chunk, ReadOnlySpan<byte> data, int minimumSubChunkY, int subChunkCount) {
        if (data.Length != 768)
            throw new InvalidDataException("The legacy LevelDB heightmap and biomes are invalid.");

        for (int section = minimumSubChunkY; section < minimumSubChunkY + subChunkCount; section++) {
            BiomeStorage biomes = new(data[512]) { Initialized = true };
            for (int localZ = 0; localZ < 16; localZ++) {
                for (int localX = 0; localX < 16; localX++) {
                    int biome = data[512 + localZ * 16 + localX];
                    for (int y = 0; y < 16; y++) biomes.SetBiome(localX, y, localZ, biome);
                }
            }
            chunk.GetOrCreateSubChunk(section).Biomes = biomes;
        }
    }
}
