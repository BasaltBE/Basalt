using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class BoolAttributeData : AttributeValue {
    internal override AttributeValueKind Selector => AttributeValueKind.Boolean;
    public bool Value;
    public string Operation = string.Empty;

    public override void Read(ref BinaryReader reader) {
        Value = reader.ReadBool();
        Operation = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteBool(Value);
        writer.WriteVarString(Operation);
    }
}
