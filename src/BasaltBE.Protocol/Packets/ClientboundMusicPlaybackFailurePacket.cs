using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(365)]
public sealed class ClientboundMusicPlaybackFailurePacket : DataPacket {
    public MusicPlaybackFailureEntry[] Failures = [];

    public override void Deserialize(ref BinaryReader reader) {
        uint failuresCount = reader.ReadVarUInt();
        if (failuresCount > 28 || failuresCount > reader.Remaining) throw new InvalidDataException("Invalid failures count.");
        Failures = new MusicPlaybackFailureEntry[failuresCount];
        for (int i = 0; i < Failures.Length; i++) {
            Failures[i] = new();
            Failures[i].Read(ref reader);
        }
    }

    public override void Serialize(ref BinaryWriter writer) {
        if (Failures.Length > 28) throw new InvalidDataException("Invalid failures count.");
        writer.WriteVarUInt((uint)Failures.Length);
        foreach (MusicPlaybackFailureEntry entry in Failures) entry.Write(ref writer);
    }
}
