using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class NoiseTransitionAttributeData : AttributeValueSource {
    internal override AttributeValueSourceKind Selector => AttributeValueSourceKind.NoiseTransition;
    public AttributeValue FromAttribute = new BoolAttributeData();
    public AttributeValue ToAttribute = new BoolAttributeData();
    public AttributeNoiseTransitionSettings Settings = new();

    public override void Read(ref BinaryReader reader) {
        AttributeValue fromAttribute = ((AttributeValueKind)reader.ReadVarUInt()) switch {
            AttributeValueKind.Boolean => new BoolAttributeData(),
            AttributeValueKind.Float => new FloatAttributeData(),
            AttributeValueKind.Color => new ColorAttributeData(),
            AttributeValueKind.String => new StringAttributeData(),
            _ => throw new InvalidDataException("Unknown AttributeValue selector.")
        };
        fromAttribute.Read(ref reader);
        FromAttribute = fromAttribute;

        AttributeValue toAttribute = ((AttributeValueKind)reader.ReadVarUInt()) switch {
            AttributeValueKind.Boolean => new BoolAttributeData(),
            AttributeValueKind.Float => new FloatAttributeData(),
            AttributeValueKind.Color => new ColorAttributeData(),
            AttributeValueKind.String => new StringAttributeData(),
            _ => throw new InvalidDataException("Unknown AttributeValue selector.")
        };
        toAttribute.Read(ref reader);
        ToAttribute = toAttribute;
        Settings.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)FromAttribute.Selector);
        FromAttribute.Write(ref writer);

        writer.WriteVarUInt((uint)ToAttribute.Selector);
        ToAttribute.Write(ref writer);
        Settings.Write(ref writer);
    }
}
