using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class FloatAttributeData : AttributeValue {
    internal override AttributeValueKind Selector => AttributeValueKind.Float;
    public float Value;
    public string Operation = string.Empty;
    public float? ConstraintMin;
    public float? ConstraintMax;

    public override void Read(ref BinaryReader reader) {
        Value = reader.ReadF32(true);
        Operation = reader.ReadVarString();
        ConstraintMin = reader.ReadBool() ? reader.ReadF32(true) : null;
        ConstraintMax = reader.ReadBool() ? reader.ReadF32(true) : null;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteF32(Value, true);
        writer.WriteVarString(Operation);
        writer.WriteBool(ConstraintMin is not null);
        if (ConstraintMin is float valueConstraintMin) writer.WriteF32(valueConstraintMin, true);
        writer.WriteBool(ConstraintMax is not null);
        if (ConstraintMax is float valueConstraintMax) writer.WriteF32(valueConstraintMax, true);
    }
}
