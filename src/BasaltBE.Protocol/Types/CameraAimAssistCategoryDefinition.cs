using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class CameraAimAssistCategoryDefinition : DataType {
    public string Name = string.Empty;
    public CameraAimAssistCategoryPriorities Priorities = new();

    public override void Read(ref BinaryReader reader) {
        Name = reader.ReadVarString();
        Priorities.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Name);
        Priorities.Write(ref writer);
    }
}
