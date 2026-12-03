using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(359)]
public sealed class ClientboundPlayAudioContentPacket : DataPacket {
    public SignedAudioContent SharedMetadata = new();
    public SignedAudioContent PlaybackContent = new();
    public string PlaybackType = "Music";
    public PlaySoundData Sound = new();

    public override void Deserialize(ref BinaryReader reader) {
        SharedMetadata.Read(ref reader);
        PlaybackContent.Read(ref reader);
        PlaybackType = reader.ReadVarString();
        Sound.Read(ref reader);
    }

    public override void Serialize(ref BinaryWriter writer) {
        SharedMetadata.Write(ref writer);
        PlaybackContent.Write(ref writer);
        writer.WriteVarString(PlaybackType);
        Sound.Write(ref writer);
    }
}
