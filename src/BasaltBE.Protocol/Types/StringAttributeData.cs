using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class StringAttributeData : AttributeValue {
    internal override AttributeValueKind Selector => AttributeValueKind.String;
    public string Value = string.Empty;
    public string Operation = string.Empty;

    public override void Read(ref BinaryReader reader) {
        Value = reader.ReadVarString();
        Operation = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Value);
        writer.WriteVarString(Operation);
    }
}
