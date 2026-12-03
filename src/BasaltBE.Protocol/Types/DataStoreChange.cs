using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreChange : DataStoreEntry {
    public override DataStoreEntryKind Kind => DataStoreEntryKind.Change;
    public uint UpdateCount;
    public DataStoreValue Value = new();

    public override void Read(ref BinaryReader reader) {
        VariableName = ReadName(ref reader);
        UpdateCount = reader.ReadUInt32(true);
        if (UpdateCount == uint.MaxValue) throw new InvalidDataException("Invalid data store update count.");
        Value.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(VariableName);
        writer.WriteUInt32(UpdateCount, true);
        Value.Write(ref writer);
    }
}
