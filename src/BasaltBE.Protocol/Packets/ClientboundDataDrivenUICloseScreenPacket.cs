using Basalt.Binary;
using BasaltBE.Protocol.Attributes;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(334)]
public sealed class ClientboundDataDrivenUICloseScreenPacket : DataPacket {
    public uint? FormId;

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteBool(FormId.HasValue);
        if (FormId is uint id) writer.WriteUInt32(id, true);
    }

    public override void Deserialize(ref BinaryReader reader) =>
        FormId = reader.ReadBool() ? reader.ReadUInt32(true) : null;
}
