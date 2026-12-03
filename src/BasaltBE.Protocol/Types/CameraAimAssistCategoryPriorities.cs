using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class CameraAimAssistCategoryPriorities : DataType {
    public Dictionary<string, int> Entities = new(StringComparer.Ordinal);
    public Dictionary<string, int> Blocks = new(StringComparer.Ordinal);
    public Dictionary<string, int> BlockTags = new(StringComparer.Ordinal);
    public Dictionary<string, int> EntityTypeFamilies = new(StringComparer.Ordinal);
    public int? EntityDefault;
    public int? BlockDefault;

    public override void Read(ref BinaryReader reader) {
        uint entitiesCount = reader.ReadVarUInt();
        if (entitiesCount > reader.Remaining) throw new InvalidDataException("Invalid Entities count.");

        Entities = new((int)entitiesCount, StringComparer.Ordinal);
        for (int i = 0; i < entitiesCount; i++) {
            string key = reader.ReadVarString();
            int priority = reader.ReadInt32(true);
            Entities.Add(key, priority);
        }

        uint blocksCount = reader.ReadVarUInt();
        if (blocksCount > reader.Remaining) throw new InvalidDataException("Invalid Blocks count.");

        Blocks = new((int)blocksCount, StringComparer.Ordinal);
        for (int i = 0; i < blocksCount; i++) {
            string key = reader.ReadVarString();
            int priority = reader.ReadInt32(true);
            Blocks.Add(key, priority);
        }

        uint blockTagsCount = reader.ReadVarUInt();
        if (blockTagsCount > reader.Remaining) throw new InvalidDataException("Invalid BlockTags count.");

        BlockTags = new((int)blockTagsCount, StringComparer.Ordinal);
        for (int i = 0; i < blockTagsCount; i++) {
            string key = reader.ReadVarString();
            int priority = reader.ReadInt32(true);
            BlockTags.Add(key, priority);
        }

        uint entityTypeFamiliesCount = reader.ReadVarUInt();
        if (entityTypeFamiliesCount > reader.Remaining) throw new InvalidDataException("Invalid EntityTypeFamilies count.");

        EntityTypeFamilies = new((int)entityTypeFamiliesCount, StringComparer.Ordinal);
        for (int i = 0; i < entityTypeFamiliesCount; i++) {
            string key = reader.ReadVarString();
            int priority = reader.ReadInt32(true);
            EntityTypeFamilies.Add(key, priority);
        }

        EntityDefault = reader.ReadBool() ? reader.ReadInt32(true) : null;
        BlockDefault = reader.ReadBool() ? reader.ReadInt32(true) : null;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)Entities.Count);
        foreach ((string key, int priority) in Entities) {
            writer.WriteVarString(key);
            writer.WriteInt32(priority, true);
        }

        writer.WriteVarUInt((uint)Blocks.Count);
        foreach ((string key, int priority) in Blocks) {
            writer.WriteVarString(key);
            writer.WriteInt32(priority, true);
        }

        writer.WriteVarUInt((uint)BlockTags.Count);
        foreach ((string key, int priority) in BlockTags) {
            writer.WriteVarString(key);
            writer.WriteInt32(priority, true);
        }

        writer.WriteVarUInt((uint)EntityTypeFamilies.Count);
        foreach ((string key, int priority) in EntityTypeFamilies) {
            writer.WriteVarString(key);
            writer.WriteInt32(priority, true);
        }

        writer.WriteBool(EntityDefault.HasValue);
        if (EntityDefault is int entityDefault) writer.WriteInt32(entityDefault, true);

        writer.WriteBool(BlockDefault.HasValue);
        if (BlockDefault is int blockDefault) writer.WriteInt32(blockDefault, true);
    }
}
