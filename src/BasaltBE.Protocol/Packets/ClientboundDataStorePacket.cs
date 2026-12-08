using Basalt.Binary;
using BasaltBE.Protocol.Attributes;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;
using BasaltBE.Protocol.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Protocol.Packets;

[PacketId(330)]
public sealed class ClientboundDataStorePacket : DataPacket {
    public DataStoreEntry[] Updates = [];

    public override void Serialize(ref BinaryWriter writer) {
        if (Updates.Length > 500) throw new InvalidDataException("Too many data store entries.");
        writer.WriteVarUInt((uint)Updates.Length);
        foreach (DataStoreEntry entry in Updates) {
            writer.WriteVarUInt((uint)entry.Kind);
            entry.Write(ref writer);
        }
    }

    public override void Deserialize(ref BinaryReader reader) {
        uint count = reader.ReadVarUInt();
        if (count > 500) throw new InvalidDataException("Too many data store entries.");

        Updates = new DataStoreEntry[count];
        for (int i = 0; i < Updates.Length; i++) {
            DataStoreEntry entry = (DataStoreEntryKind)reader.ReadVarUInt() switch {
                DataStoreEntryKind.Update => new DataStoreUpdate(),
                DataStoreEntryKind.Change => new DataStoreChange(),
                DataStoreEntryKind.Removal => new DataStoreRemoval(),
                _ => throw new InvalidDataException("Unknown data store entry.")
            };
            entry.Read(ref reader);
            Updates[i] = entry;
        }
    }
}
