using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(362)]
public sealed class ServerboundRequestOnlineMusicPlaybackPacket : DataPacket {
    public uint RequestId;
    public string SoundEventName = string.Empty;

    public override void Deserialize(ref BinaryReader reader) {
        RequestId = reader.ReadUInt32(true);
        SoundEventName = reader.ReadVarString();
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteUInt32(RequestId, true);
        writer.WriteVarString(SoundEventName);
    }
}
