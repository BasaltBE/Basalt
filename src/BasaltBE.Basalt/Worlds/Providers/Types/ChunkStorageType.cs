namespace BasaltBE.Basalt.Worlds.Providers.Types;

public enum ChunkStorageType : byte {
    Data3D = 0x2B,
    Version = 0x2C,
    Data2D = 0x2D,
    SubChunk = 0x2F,
    BlockActor = 0x31,
    PendingTicks = 0x33,
    FinalizedState = 0x36,
    MetadataHash = 0x3F,
    BlendingData = 0x40,
    ActorDigestVersion = 0x41,
    LegacyVersion = 0x76
}
