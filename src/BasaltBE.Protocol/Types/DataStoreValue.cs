using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreValue(object? value = null) : DataType {
    public object? Value = value;

    public override void Read(ref BinaryReader reader) {
        int remaining = 8192;
        Value = ReadValue(ref reader, 0, ref remaining);
    }

    private static object? ReadValue(ref BinaryReader reader, int depth, ref int remaining) {
        if (depth > 32 || --remaining < 0) throw new InvalidDataException("Data store value exceeds the size limit.");

        switch ((DataStoreValueKind)reader.ReadUInt32(true)) {
            case DataStoreValueKind.None: return null;
            case DataStoreValueKind.Boolean: return reader.ReadBool();
            case DataStoreValueKind.Integer: return reader.ReadInt64(true);
            case DataStoreValueKind.Number: return BitConverter.Int64BitsToDouble(reader.ReadInt64(true));
            case DataStoreValueKind.String: return reader.ReadVarString();
            case DataStoreValueKind.List: {
                uint count = reader.ReadVarUInt();
                if (count > remaining) throw new InvalidDataException("Data store list exceeds the size limit.");

                object?[] list = new object?[count];
                for (int i = 0; i < list.Length; i++) list[i] = ReadValue(ref reader, depth + 1, ref remaining);
                return list;
            }
            case DataStoreValueKind.Object: {
                uint count = reader.ReadVarUInt();
                if (count > remaining) throw new InvalidDataException("Data store object exceeds the size limit.");

                Dictionary<string, object?> map = new((int)count, StringComparer.Ordinal);
                for (int i = 0; i < count; i++) {
                    string key = reader.ReadVarString();
                    if (!map.TryAdd(key, ReadValue(ref reader, depth + 1, ref remaining)))
                        throw new InvalidDataException("Duplicate data store key.");
                }

                return map;
            }
            default: throw new InvalidDataException("Unknown data store value.");
        }
    }

    public override void Write(ref BinaryWriter writer) {
        int remaining = 8192;
        WriteValue(ref writer, Value, 0, ref remaining);
    }

    private static void WriteValue(ref BinaryWriter writer, object? value, int depth, ref int remaining) {
        if (depth > 32 || --remaining < 0) throw new InvalidDataException("Data store value exceeds the size limit.");

        switch (value) {
            case null:
                writer.WriteUInt32((uint)DataStoreValueKind.None, true);
                break;
            case bool flag:
                writer.WriteUInt32((uint)DataStoreValueKind.Boolean, true);
                writer.WriteBool(flag);
                break;
            case long integer:
                writer.WriteUInt32((uint)DataStoreValueKind.Integer, true);
                writer.WriteInt64(integer, true);
                break;
            case double number:
                writer.WriteUInt32((uint)DataStoreValueKind.Number, true);
                writer.WriteInt64(BitConverter.DoubleToInt64Bits(number), true);
                break;
            case string text:
                writer.WriteUInt32((uint)DataStoreValueKind.String, true);
                writer.WriteVarString(text);
                break;
            case IReadOnlyList<object?> list:
                writer.WriteUInt32((uint)DataStoreValueKind.List, true);
                writer.WriteVarUInt((uint)list.Count);
                foreach (object? child in list) WriteValue(ref writer, child, depth + 1, ref remaining);
                break;
            case IReadOnlyDictionary<string, object?> map:
                writer.WriteUInt32((uint)DataStoreValueKind.Object, true);
                writer.WriteVarUInt((uint)map.Count);
                foreach ((string key, object? child) in map) {
                    writer.WriteVarString(key);
                    WriteValue(ref writer, child, depth + 1, ref remaining);
                }
                break;
            default: throw new InvalidDataException("Unknown data store value.");
        }
    }
}
