using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class MemoryCategoryCounter : DataType {
    public byte Category;
    public ulong CurrentBytes;

    public override void Read(ref BinaryReader reader) {
        Category = reader.ReadUInt8();
        CurrentBytes = reader.ReadUInt64(true);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteUInt8(Category);
        writer.WriteUInt64(CurrentBytes, true);
    }
}
