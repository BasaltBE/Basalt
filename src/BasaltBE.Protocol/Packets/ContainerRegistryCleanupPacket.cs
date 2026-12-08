using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(317)]
public sealed class ContainerRegistryCleanupPacket : DataPacket {
    public FullContainerName[] RemovedContainers = [];

    public override void Deserialize(ref BinaryReader reader) {
        uint removedContainersCount = reader.ReadVarUInt();
        if (removedContainersCount > 1000 || removedContainersCount > reader.Remaining) throw new InvalidDataException("Invalid removedcontainers count.");
        RemovedContainers = new FullContainerName[removedContainersCount];
        for (int i = 0; i < RemovedContainers.Length; i++) {
            RemovedContainers[i] = new();
            RemovedContainers[i].Read(ref reader);
        }
    }

    public override void Serialize(ref BinaryWriter writer) {
        if (RemovedContainers.Length > 1000) throw new InvalidDataException("Invalid removedcontainers count.");
        writer.WriteVarUInt((uint)RemovedContainers.Length);
        foreach (FullContainerName entry in RemovedContainers) entry.Write(ref writer);
    }
}
