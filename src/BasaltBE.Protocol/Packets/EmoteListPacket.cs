using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(152)]
public sealed class EmoteListPacket : DataPacket {
    public ulong ActorRuntimeId;
    public Uuid[] Emotes = [];

    public override void Deserialize(ref BinaryReader reader) {
        ActorRuntimeId = reader.ReadVarULong();
        uint count = reader.ReadVarUInt();
        if (count > 6) throw new InvalidDataException("Too many emotes.");
        Emotes = new Uuid[count];
        for (int i = 0; i < Emotes.Length; i++) {
            Emotes[i] = new Uuid();
            Emotes[i].Read(ref reader);
        }
    }

    public override void Serialize(ref BinaryWriter writer) {
        if (Emotes.Length > 6) throw new InvalidDataException("Too many emotes.");
        writer.WriteVarULong(ActorRuntimeId);
        writer.WriteVarUInt((uint)Emotes.Length);
        foreach (Uuid emote in Emotes) emote.Write(ref writer);
    }
}
