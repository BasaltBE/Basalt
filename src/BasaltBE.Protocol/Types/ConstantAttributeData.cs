using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class ConstantAttributeData : AttributeValueSource {
    internal override AttributeValueSourceKind Selector => AttributeValueSourceKind.Constant;
    public AttributeValue Attribute = new BoolAttributeData();

    public override void Read(ref BinaryReader reader) {
        AttributeValue attribute = ((AttributeValueKind)reader.ReadVarUInt()) switch {
            AttributeValueKind.Boolean => new BoolAttributeData(),
            AttributeValueKind.Float => new FloatAttributeData(),
            AttributeValueKind.Color => new ColorAttributeData(),
            AttributeValueKind.String => new StringAttributeData(),
            _ => throw new InvalidDataException("Unknown AttributeValue selector.")
        };
        attribute.Read(ref reader);
        Attribute = attribute;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)Attribute.Selector);
        Attribute.Write(ref writer);
    }
}
