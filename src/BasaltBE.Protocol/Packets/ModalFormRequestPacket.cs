using BasaltBE.Protocol.Attributes;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(100)]
public sealed class ModalFormRequestPacket : DataPacket {
    public uint FormId;
    public string FormData = string.Empty;

    public override void Deserialize(ref BinaryReader reader) {
        FormId = reader.ReadVarUInt();
        FormData = reader.ReadVarString();
        if (FormData.Length > 1024 * 1024) throw new InvalidDataException("Form data exceeds the size limit.");
    }

    public override void Serialize(ref BinaryWriter writer) {
        if (FormData.Length > 1024 * 1024) throw new InvalidDataException("Form data exceeds the size limit.");
        writer.WriteVarUInt(FormId);
        writer.WriteVarString(FormData);
    }
}
