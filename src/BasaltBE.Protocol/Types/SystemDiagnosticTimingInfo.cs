using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class SystemDiagnosticTimingInfo : DataType {
    public string DisplayName = string.Empty;
    public ulong SystemIndex;
    public ulong TimeInNanoseconds;
    public byte PercentOfTotal;

    public override void Read(ref BinaryReader reader) {
        DisplayName = reader.ReadVarString();
        SystemIndex = reader.ReadUInt64(true);
        TimeInNanoseconds = reader.ReadUInt64(true);
        PercentOfTotal = reader.ReadUInt8();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(DisplayName);
        writer.WriteUInt64(SystemIndex, true);
        writer.WriteUInt64(TimeInNanoseconds, true);
        writer.WriteUInt8(PercentOfTotal);
    }
}
