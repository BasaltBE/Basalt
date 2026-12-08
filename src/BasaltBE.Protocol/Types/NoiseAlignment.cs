using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class NoiseAlignment : DataType {
    public byte Type;
    public uint Value;

    public override void Read(ref BinaryReader reader) {
        Type = reader.ReadUInt8();
        Value = reader.ReadVarUInt();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteUInt8(Type);
        writer.WriteVarUInt(Value);
    }
}
