using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class AttributeTransitionSettings : DataType {
    public uint TotalTransitionTicks;
    public uint CurrentTransitionTicks;
    public uint Easing;
    public string ClockName = string.Empty;

    public override void Read(ref BinaryReader reader) {
        TotalTransitionTicks = reader.ReadVarUInt();
        CurrentTransitionTicks = reader.ReadVarUInt();
        Easing = reader.ReadVarUInt();
        ClockName = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarUInt(TotalTransitionTicks);
        writer.WriteVarUInt(CurrentTransitionTicks);
        writer.WriteVarUInt(Easing);
        writer.WriteVarString(ClockName);
    }
}
