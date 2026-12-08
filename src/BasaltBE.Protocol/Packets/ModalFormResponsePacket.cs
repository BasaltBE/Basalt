using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(101)]
public sealed class ModalFormResponsePacket : DataPacket {
    public uint FormId;
    public string? ResponseData;
    public ModalFormCancelReason? CancelReason;

    public override void Deserialize(ref BinaryReader reader) {
        FormId = reader.ReadVarUInt();
        ResponseData = reader.ReadBool() ? reader.ReadVarString() : null;
        if (reader.ReadBool()) {
            ModalFormCancelReason reason = (ModalFormCancelReason)reader.ReadUInt8();
            if (!Enum.IsDefined(reason)) throw new InvalidDataException("Form cancel reason is invalid.");
            CancelReason = reason;
        }
        if (ResponseData?.Length > 1024 * 1024) throw new InvalidDataException("Form response exceeds the size limit.");
    }

    public override void Serialize(ref BinaryWriter writer) {
        if (ResponseData?.Length > 1024 * 1024) throw new InvalidDataException("Form response exceeds the size limit.");
        writer.WriteVarUInt(FormId);
        writer.WriteBool(ResponseData is not null);
        if (ResponseData is not null) writer.WriteVarString(ResponseData);
        writer.WriteBool(CancelReason is not null);
        if (CancelReason is { } reason) writer.WriteUInt8((byte)reason);
    }
}
