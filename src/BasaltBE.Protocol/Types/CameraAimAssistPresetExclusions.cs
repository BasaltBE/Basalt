using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class CameraAimAssistPresetExclusions : DataType {
    public string[] Blocks = [];
    public string[] Entities = [];
    public string[] BlockTags = [];
    public string[] EntityTypeFamilies = [];

    public override void Read(ref BinaryReader reader) {
        uint blocksCount = reader.ReadVarUInt();
        if (blocksCount > reader.Remaining) throw new InvalidDataException("Invalid Blocks count.");

        Blocks = new string[blocksCount];
        for (int i = 0; i < Blocks.Length; i++) Blocks[i] = reader.ReadVarString();

        uint entitiesCount = reader.ReadVarUInt();
        if (entitiesCount > reader.Remaining) throw new InvalidDataException("Invalid Entities count.");

        Entities = new string[entitiesCount];
        for (int i = 0; i < Entities.Length; i++) Entities[i] = reader.ReadVarString();

        uint blockTagsCount = reader.ReadVarUInt();
        if (blockTagsCount > reader.Remaining) throw new InvalidDataException("Invalid BlockTags count.");

        BlockTags = new string[blockTagsCount];
        for (int i = 0; i < BlockTags.Length; i++) BlockTags[i] = reader.ReadVarString();

        uint entityTypeFamiliesCount = reader.ReadVarUInt();
        if (entityTypeFamiliesCount > reader.Remaining) throw new InvalidDataException("Invalid EntityTypeFamilies count.");

        EntityTypeFamilies = new string[entityTypeFamiliesCount];
        for (int i = 0; i < EntityTypeFamilies.Length; i++) EntityTypeFamilies[i] = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)Blocks.Length);
        foreach (string block in Blocks) writer.WriteVarString(block);

        writer.WriteVarUInt((uint)Entities.Length);
        foreach (string entity in Entities) writer.WriteVarString(entity);

        writer.WriteVarUInt((uint)BlockTags.Length);
        foreach (string tag in BlockTags) writer.WriteVarString(tag);

        writer.WriteVarUInt((uint)EntityTypeFamilies.Length);
        foreach (string family in EntityTypeFamilies) writer.WriteVarString(family);
    }
}
