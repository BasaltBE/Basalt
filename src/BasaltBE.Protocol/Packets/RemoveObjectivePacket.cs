using Basalt.Binary;
using BasaltBE.Protocol.Attributes;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(106)]
public sealed class RemoveObjectivePacket : DataPacket {
    public string ObjectiveName = string.Empty;

    public override void Serialize(ref BinaryWriter writer) => writer.WriteVarString(ObjectiveName);

    public override void Deserialize(ref BinaryReader reader) => ObjectiveName = reader.ReadVarString();
}
