using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class UpdateAttributeLayersData : AttributeLayerUpdate {
    internal override AttributeLayerUpdateKind Selector => AttributeLayerUpdateKind.UpdateLayers;
    public AttributeLayerData[] Layers = [];

    public override void Read(ref BinaryReader reader) {
        uint layersCount = reader.ReadVarUInt();
        if (layersCount > 512 || layersCount > reader.Remaining) throw new InvalidDataException("Invalid Layers count.");
        Layers = new AttributeLayerData[layersCount];
        for (int i = 0; i < Layers.Length; i++) {
            Layers[i] = new();
            Layers[i].Read(ref reader);
        }
    }

    public override void Write(ref BinaryWriter writer) {
        if (Layers.Length > 512) throw new InvalidDataException("Invalid Layers count.");
        writer.WriteVarUInt((uint)Layers.Length);
        foreach (AttributeLayerData item in Layers) item.Write(ref writer);
    }
}
