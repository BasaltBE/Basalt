using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(320)]
public sealed class CameraAimAssistPresetsPacket : DataPacket {
    public CameraAimAssistCategoryDefinition[] Categories = [];
    public CameraAimAssistPresetDefinition[] Presets = [];
    public CameraAimAssistPresetsOperation Operation;

    public override void Deserialize(ref BinaryReader reader) {
        uint categoriesCount = reader.ReadVarUInt();
        if (categoriesCount > reader.Remaining) throw new InvalidDataException("Invalid Categories count.");
        Categories = new CameraAimAssistCategoryDefinition[categoriesCount];
        for (int i = 0; i < Categories.Length; i++) {
            Categories[i] = new();
            Categories[i].Read(ref reader);
        }
        uint presetsCount = reader.ReadVarUInt();
        if (presetsCount > reader.Remaining) throw new InvalidDataException("Invalid Presets count.");
        Presets = new CameraAimAssistPresetDefinition[presetsCount];
        for (int i = 0; i < Presets.Length; i++) {
            Presets[i] = new();
            Presets[i].Read(ref reader);
        }
        Operation = (CameraAimAssistPresetsOperation)reader.ReadUInt8();
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)Categories.Length);
        foreach (CameraAimAssistCategoryDefinition item in Categories) item.Write(ref writer);
        writer.WriteVarUInt((uint)Presets.Length);
        foreach (CameraAimAssistPresetDefinition item in Presets) item.Write(ref writer);
        writer.WriteUInt8((byte)Operation);
    }
}
