using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(367)]
public sealed class VirtualContainerClosePacket : DataPacket {
    public ulong SessionId;
    public VirtualContainerCloseKind Kind;
    public VirtualContainerCloseCause Cause;

    public override void Deserialize(ref BinaryReader reader) {
        SessionId = reader.ReadVarULong();
        Kind = (VirtualContainerCloseKind)reader.ReadUInt8();
        Cause = (VirtualContainerCloseCause)reader.ReadUInt8();
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteVarULong(SessionId);
        writer.WriteUInt8((byte)Kind);
        writer.WriteUInt8((byte)Cause);
    }
}
