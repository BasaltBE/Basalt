using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class AttributeNoiseTransitionSettings : DataType {
    public uint TotalTransitionTicks;
    public uint CurrentTransitionTicks;
    public uint Easing;
    public string ClockName = string.Empty;
    public uint LocalTransitionTicks;
    public string NoiseName = string.Empty;
    public NoiseAlignment NoiseAlignment = new();

    public override void Read(ref BinaryReader reader) {
        TotalTransitionTicks = reader.ReadVarUInt();
        CurrentTransitionTicks = reader.ReadVarUInt();
        Easing = reader.ReadVarUInt();
        ClockName = reader.ReadVarString();
        LocalTransitionTicks = reader.ReadVarUInt();
        NoiseName = reader.ReadVarString();
        NoiseAlignment.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarUInt(TotalTransitionTicks);
        writer.WriteVarUInt(CurrentTransitionTicks);
        writer.WriteVarUInt(Easing);
        writer.WriteVarString(ClockName);
        writer.WriteVarUInt(LocalTransitionTicks);
        writer.WriteVarString(NoiseName);
        NoiseAlignment.Write(ref writer);
    }
}
