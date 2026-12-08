using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class ColorAttributeData : AttributeValue {
    internal override AttributeValueKind Selector => AttributeValueKind.Color;
    public int Red;
    public int Green;
    public int Blue;
    public int Alpha;
    public string Operation = string.Empty;

    public override void Read(ref BinaryReader reader) {
        Red = reader.ReadInt32(true);
        Green = reader.ReadInt32(true);
        Blue = reader.ReadInt32(true);
        Alpha = reader.ReadInt32(true);
        Operation = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteInt32(Red, true);
        writer.WriteInt32(Green, true);
        writer.WriteInt32(Blue, true);
        writer.WriteInt32(Alpha, true);
        writer.WriteVarString(Operation);
    }
}
