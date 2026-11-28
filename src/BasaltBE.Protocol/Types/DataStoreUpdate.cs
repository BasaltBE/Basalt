using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreUpdate : DataStoreEntry {
    public override DataStoreEntryKind Kind => DataStoreEntryKind.Update;
    public string Property = string.Empty;
    public string Path = string.Empty;
    public object Value = false;
    public uint PropertyVersion;
    public uint PathVersion;

    public override void Read(ref BinaryReader reader) {
        Store = ReadName(ref reader);
        Property = ReadName(ref reader);
        Path = ReadName(ref reader, allowEmpty: true);
        Value = (DataStoreUpdateValueKind)reader.ReadVarUInt() switch {
            DataStoreUpdateValueKind.Number => BitConverter.Int64BitsToDouble(reader.ReadInt64(true)),
            DataStoreUpdateValueKind.Boolean => reader.ReadBool(),
            DataStoreUpdateValueKind.String => reader.ReadVarString(),
            _ => throw new InvalidDataException("Unknown data store update value.")
        };
        if (Value is string value && System.Text.Encoding.UTF8.GetByteCount(value) > 5000)
            throw new InvalidDataException("Data store update text exceeds the size limit.");

        PropertyVersion = reader.ReadUInt32(true);
        PathVersion = reader.ReadUInt32(true);
        if (PropertyVersion == uint.MaxValue || PathVersion == uint.MaxValue)
            throw new InvalidDataException("Invalid data store update version.");
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Store);
        writer.WriteVarString(Property);
        writer.WriteVarString(Path);
        switch (Value) {
            case double number:
                writer.WriteVarUInt((uint)DataStoreUpdateValueKind.Number);
                writer.WriteInt64(BitConverter.DoubleToInt64Bits(number), true);
                break;
            case bool flag:
                writer.WriteVarUInt((uint)DataStoreUpdateValueKind.Boolean);
                writer.WriteBool(flag);
                break;
            case string value:
                writer.WriteVarUInt((uint)DataStoreUpdateValueKind.String);
                writer.WriteVarString(value);
                break;
            default:
                throw new InvalidDataException("Unknown data store update value.");
        }

        writer.WriteUInt32(PropertyVersion, true);
        writer.WriteUInt32(PathVersion, true);
    }
}
