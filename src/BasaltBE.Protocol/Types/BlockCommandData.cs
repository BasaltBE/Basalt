using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class BlockCommandData : DataType {
    public BlockPos Position = new();
    public uint Mode;
    public bool RedstoneMode;
    public bool Conditional;

    public override void Read(ref BinaryReader reader) {
        Position.Read(ref reader);
        Mode = reader.ReadVarUInt();
        RedstoneMode = reader.ReadBool();
        Conditional = reader.ReadBool();
    }

    public override void Write(ref BinaryWriter writer) {
        Position.Write(ref writer);
        writer.WriteVarUInt(Mode);
        writer.WriteBool(RedstoneMode);
        writer.WriteBool(Conditional);
    }
}
