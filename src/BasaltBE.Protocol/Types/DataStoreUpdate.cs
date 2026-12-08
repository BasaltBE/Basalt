using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreUpdate : DataStoreEntry {
    public override DataStoreEntryKind Kind => DataStoreEntryKind.Update;
    public DataStoreValue Value = new();
    public uint UpdateCount;

    public override void Read(ref BinaryReader reader) {
        VariableName = ReadName(ref reader);
        Value.Read(ref reader);
        UpdateCount = reader.ReadUInt32(true);
        if (UpdateCount == uint.MaxValue) throw new InvalidDataException("Invalid data store update count.");
        if (Value.Value is string text && System.Text.Encoding.UTF8.GetByteCount(text) > 5000)
            throw new InvalidDataException("Data store update text exceeds the size limit.");
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(VariableName);
        Value.Write(ref writer);
        writer.WriteUInt32(UpdateCount, true);
    }
}
