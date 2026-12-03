using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class EnvironmentAttributeData : DataType {
    public string AttributeName = string.Empty;
    public AttributeValueSource Payload = new ConstantAttributeData();

    public override void Read(ref BinaryReader reader) {
        AttributeName = reader.ReadVarString();
        AttributeValueSource payload = ((AttributeValueSourceKind)reader.ReadVarUInt()) switch {
            AttributeValueSourceKind.Constant => new ConstantAttributeData(),
            AttributeValueSourceKind.Transition => new TransitionAttributeData(),
            AttributeValueSourceKind.NoiseTransition => new NoiseTransitionAttributeData(),
            _ => throw new InvalidDataException("Unknown AttributeValueSource selector.")
        };
        payload.Read(ref reader);
        Payload = payload;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(AttributeName);
        writer.WriteVarUInt((uint)Payload.Selector);
        Payload.Write(ref writer);
    }
}
