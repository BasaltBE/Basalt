using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreChange : DataStoreEntry {
    public override DataStoreEntryKind Kind => DataStoreEntryKind.Change;
    public string Property = string.Empty;
    public uint PropertyVersion;
    public DataStoreValue Value = new();

    public override void Read(ref BinaryReader reader) {
        Store = ReadName(ref reader);
        Property = ReadName(ref reader);
        PropertyVersion = reader.ReadUInt32(true);
        if (PropertyVersion == uint.MaxValue) throw new InvalidDataException("Invalid data store property version.");
        Value.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Store);
        writer.WriteVarString(Property);
        writer.WriteUInt32(PropertyVersion, true);
        Value.Write(ref writer);
    }
}
