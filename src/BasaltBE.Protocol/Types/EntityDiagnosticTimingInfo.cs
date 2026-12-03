using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class EntityDiagnosticTimingInfo : DataType {
    public string DisplayName = string.Empty;
    public string Entity = string.Empty;
    public ulong TimeInNanoseconds;
    public byte PercentOfTotal;
    public Vec3? Position;
    public string? Dimension;

    public override void Read(ref BinaryReader reader) {
        DisplayName = reader.ReadVarString();
        Entity = reader.ReadVarString();
        TimeInNanoseconds = reader.ReadUInt64(true);
        PercentOfTotal = reader.ReadUInt8();
        Position = reader.ReadBool() ? new Vec3() : null;
        Position?.Read(ref reader);
        Dimension = reader.ReadBool() ? reader.ReadVarString() : null;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(DisplayName);
        writer.WriteVarString(Entity);
        writer.WriteUInt64(TimeInNanoseconds, true);
        writer.WriteUInt8(PercentOfTotal);
        writer.WriteBool(Position is not null);
        if (Position is Vec3 valuePosition) valuePosition.Write(ref writer);
        writer.WriteBool(Dimension is not null);
        if (Dimension is string valueDimension) writer.WriteVarString(valueDimension);
    }
}
