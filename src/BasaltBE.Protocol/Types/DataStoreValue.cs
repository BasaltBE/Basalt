using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreValue(object? value = null) : DataType {
    public object? Value = value;

    public override void Read(ref BinaryReader reader) {
        Value = (DataStoreUpdateValueKind)reader.ReadVarUInt() switch {
            DataStoreUpdateValueKind.Number => BitConverter.Int64BitsToDouble(reader.ReadInt64(true)),
            DataStoreUpdateValueKind.Boolean => reader.ReadBool(),
            DataStoreUpdateValueKind.String => reader.ReadVarString(),
            _ => throw new InvalidDataException("Unknown data store value.")
        };
    }

    public override void Write(ref BinaryWriter writer) {
        if (Value is double number) {
            writer.WriteVarUInt((uint)DataStoreUpdateValueKind.Number);
            writer.WriteInt64(BitConverter.DoubleToInt64Bits(number), true);
        } else if (Value is bool flag) {
            writer.WriteVarUInt((uint)DataStoreUpdateValueKind.Boolean);
            writer.WriteBool(flag);
        } else if (Value is string text) {
            writer.WriteVarUInt((uint)DataStoreUpdateValueKind.String);
            writer.WriteVarString(text);
        } else {
            throw new InvalidDataException("Unknown data store value.");
        }
    }
}
