using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class UpdateAttributeLayerSettingsData : AttributeLayerUpdate {
    internal override AttributeLayerUpdateKind Selector => AttributeLayerUpdateKind.UpdateLayerSettings;
    public string LayerName = string.Empty;
    public int Dimension;
    public AttributeLayerSettings Settings = new();

    public override void Read(ref BinaryReader reader) {
        LayerName = reader.ReadVarString();
        Dimension = reader.ReadZigZag();
        Settings.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(LayerName);
        writer.WriteZigZag(Dimension);
        Settings.Write(ref writer);
    }
}
