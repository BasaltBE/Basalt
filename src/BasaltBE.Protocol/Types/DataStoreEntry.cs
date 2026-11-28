using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public abstract class DataStoreEntry : DataType {
    public abstract DataStoreEntryKind Kind { get; }
    public string Store = string.Empty;

    protected static string ReadName(ref BinaryReader reader, bool allowEmpty = false) {
        string name = reader.ReadVarString();
        if ((!allowEmpty && name.Length == 0) || System.Text.Encoding.UTF8.GetByteCount(name) > 1000)
            throw new InvalidDataException("Invalid data store name or path.");

        return name;
    }
}
