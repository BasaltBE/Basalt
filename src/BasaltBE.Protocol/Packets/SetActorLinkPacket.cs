using Basalt.Binary;
using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(41)]
public sealed class SetActorLinkPacket : DataPacket {
    public ActorLink Link = new();

    public override void Deserialize(ref BinaryReader reader) => Link.Read(ref reader);

    public override void Serialize(ref BinaryWriter writer) => Link.Write(ref writer);
}
