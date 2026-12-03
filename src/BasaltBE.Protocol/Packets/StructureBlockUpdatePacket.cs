using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(90)]
public sealed class StructureBlockUpdatePacket : DataPacket {
    public BlockPos Position = new();
    public StructureEditorData StructureData = new();
    public bool Trigger;
    public bool Waterlogged;
    public bool KeepStructureVoid;

    public override void Deserialize(ref BinaryReader reader) {
        Position.Read(ref reader);
        StructureData.Read(ref reader);
        Trigger = reader.ReadBool();
        Waterlogged = reader.ReadBool();
        KeepStructureVoid = reader.ReadBool();
    }

    public override void Serialize(ref BinaryWriter writer) {
        Position.Write(ref writer);
        StructureData.Write(ref writer);
        writer.WriteBool(Trigger);
        writer.WriteBool(Waterlogged);
        writer.WriteBool(KeepStructureVoid);
    }
}
