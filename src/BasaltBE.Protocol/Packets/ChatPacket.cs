using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(361)]
public sealed class ChatPacket : DataPacket {
    public SignedChat SignedChat = new();
    public string? RoomId;
    public ChatFormatting? Formatting;

    public override void Deserialize(ref BinaryReader reader) {
        SignedChat.Read(ref reader);
        RoomId = reader.ReadBool() ? reader.ReadVarString() : null;
        Formatting = reader.ReadBool() ? new ChatFormatting() : null;
        Formatting?.Read(ref reader);
    }

    public override void Serialize(ref BinaryWriter writer) {
        SignedChat.Write(ref writer);
        writer.WriteBool(RoomId is not null);
        if (RoomId is string roomId) writer.WriteVarString(roomId);
        writer.WriteBool(Formatting is not null);
        if (Formatting is ChatFormatting formatting) formatting.Write(ref writer);
    }
}
