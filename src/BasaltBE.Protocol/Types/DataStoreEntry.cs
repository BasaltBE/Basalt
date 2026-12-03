using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public abstract class DataStoreEntry : DataType {
    public abstract DataStoreEntryKind Kind { get; }
    public string VariableName = string.Empty;

    protected static string ReadName(ref BinaryReader reader) {
        string name = reader.ReadVarString();
        if (name.Length == 0 || System.Text.Encoding.UTF8.GetByteCount(name) > 2000)
            throw new InvalidDataException("Invalid data store variable name.");

        return name;
    }
}
