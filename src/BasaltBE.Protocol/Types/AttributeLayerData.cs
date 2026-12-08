using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class AttributeLayerData : DataType {
    public string Name = string.Empty;
    public int Dimension;
    public AttributeLayerSettings Settings = new();
    public EnvironmentAttributeData[] Attributes = [];

    public override void Read(ref BinaryReader reader) {
        Name = reader.ReadVarString();
        Dimension = reader.ReadZigZag();
        Settings.Read(ref reader);
        uint attributesCount = reader.ReadVarUInt();
        if (attributesCount > 1024 || attributesCount > reader.Remaining) throw new InvalidDataException("Invalid Attributes count.");
        Attributes = new EnvironmentAttributeData[attributesCount];
        for (int i = 0; i < Attributes.Length; i++) {
            Attributes[i] = new();
            Attributes[i].Read(ref reader);
        }
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Name);
        writer.WriteZigZag(Dimension);
        Settings.Write(ref writer);
        if (Attributes.Length > 1024) throw new InvalidDataException("Invalid Attributes count.");
        writer.WriteVarUInt((uint)Attributes.Length);
        foreach (EnvironmentAttributeData item in Attributes) item.Write(ref writer);
    }
}
