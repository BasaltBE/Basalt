using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class SystemCategory : DataType {
    public string CategoryName = string.Empty;
    public ulong SystemIndex;

    public override void Read(ref BinaryReader reader) {
        CategoryName = reader.ReadVarString();
        SystemIndex = reader.ReadUInt64(true);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(CategoryName);
        writer.WriteUInt64(SystemIndex, true);
    }
}
