using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(363)]
public sealed class ClientboundOnlineMusicPlaybackResponsePacket : DataPacket {
    public uint RequestId;
    public string State = string.Empty;
    public SignedAudioContent SharedMetadata = new();
    public SignedAudioContent PlaybackContent = new();

    public override void Deserialize(ref BinaryReader reader) {
        RequestId = reader.ReadUInt32(true);
        State = reader.ReadVarString();
        SharedMetadata.Read(ref reader);
        PlaybackContent.Read(ref reader);
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteUInt32(RequestId, true);
        writer.WriteVarString(State);
        SharedMetadata.Write(ref writer);
        PlaybackContent.Write(ref writer);
    }
}
