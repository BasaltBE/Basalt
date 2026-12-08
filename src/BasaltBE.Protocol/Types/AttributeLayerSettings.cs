using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class AttributeLayerSettings : DataType {
    public int Priority;
    public float Weight;
    public bool Enabled;
    public bool TransitionsPaused;

    public override void Read(ref BinaryReader reader) {
        Priority = reader.ReadInt32(true);
        Weight = reader.ReadF32(true);
        Enabled = reader.ReadBool();
        TransitionsPaused = reader.ReadBool();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteInt32(Priority, true);
        writer.WriteF32(Weight, true);
        writer.WriteBool(Enabled);
        writer.WriteBool(TransitionsPaused);
    }
}
