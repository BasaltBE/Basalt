using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(322)]
public sealed class ClientMovementPredictionSyncPacket : DataPacket {
    public ActorDataFlagComponent ActorFlags = new();
    public Vec3 BoundingBox = new();
    public readonly float[] MovementAttributes = new float[9];
    public long ActorUniqueId;
    public bool Flying;

    public override void Deserialize(ref BinaryReader reader) {
        ActorFlags.Read(ref reader);
        BoundingBox.Read(ref reader);
        for (int i = 0; i < MovementAttributes.Length; i++)
            MovementAttributes[i] = reader.ReadF32(true);
        ActorUniqueId = reader.ReadZigZong();
        Flying = reader.ReadBool();
    }

    public override void Serialize(ref BinaryWriter writer) {
        ActorFlags.Write(ref writer);
        BoundingBox.Write(ref writer);
        foreach (float attribute in MovementAttributes) writer.WriteF32(attribute, true);
        writer.WriteZigZong(ActorUniqueId);
        writer.WriteBool(Flying);
    }
}
