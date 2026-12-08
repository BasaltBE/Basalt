using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(160)]
public sealed class PlayerFogPacket : DataPacket {
    public string[] FogStack = [];

    public override void Deserialize(ref BinaryReader reader) {
        uint fogStackCount = reader.ReadVarUInt();
        if (fogStackCount > 16 || fogStackCount > reader.Remaining) throw new InvalidDataException("Invalid fogstack count.");
        FogStack = new string[fogStackCount];
        for (int i = 0; i < FogStack.Length; i++) {
            FogStack[i] = reader.ReadVarString();
        }
    }

    public override void Serialize(ref BinaryWriter writer) {
        if (FogStack.Length > 16) throw new InvalidDataException("Invalid fogstack count.");
        writer.WriteVarUInt((uint)FogStack.Length);
        foreach (string entry in FogStack) writer.WriteVarString(entry);
    }
}
