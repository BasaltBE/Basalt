using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(345)]
public sealed class ClientboundAttributeLayerSyncPacket : DataPacket {
    public AttributeLayerUpdate Data = new UpdateAttributeLayersData();

    public override void Deserialize(ref BinaryReader reader) {
        AttributeLayerUpdate data = ((AttributeLayerUpdateKind)reader.ReadVarUInt()) switch {
            AttributeLayerUpdateKind.UpdateLayers => new UpdateAttributeLayersData(),
            AttributeLayerUpdateKind.UpdateLayerSettings => new UpdateAttributeLayerSettingsData(),
            AttributeLayerUpdateKind.UpdateAttributes => new UpdateEnvironmentAttributesData(),
            AttributeLayerUpdateKind.RemoveAttributes => new RemoveEnvironmentAttributesData(),
            _ => throw new InvalidDataException("Unknown AttributeLayerUpdate selector.")
        };
        data.Read(ref reader);
        Data = data;
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteVarUInt((uint)Data.Selector);
        Data.Write(ref writer);
    }
}
