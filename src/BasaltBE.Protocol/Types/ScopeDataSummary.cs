using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class ScopeDataSummary : DataType {
    public string Label = string.Empty;
    public string Indentation = string.Empty;
    public ulong TotalHighCostNanoseconds;
    public ulong TotalMidCostNanoseconds;
    public ulong TotalLowCostNanoseconds;

    public override void Read(ref BinaryReader reader) {
        Label = reader.ReadVarString();
        Indentation = reader.ReadVarString();
        TotalHighCostNanoseconds = reader.ReadUInt64(true);
        TotalMidCostNanoseconds = reader.ReadUInt64(true);
        TotalLowCostNanoseconds = reader.ReadUInt64(true);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Label);
        writer.WriteVarString(Indentation);
        writer.WriteUInt64(TotalHighCostNanoseconds, true);
        writer.WriteUInt64(TotalMidCostNanoseconds, true);
        writer.WriteUInt64(TotalLowCostNanoseconds, true);
    }
}
