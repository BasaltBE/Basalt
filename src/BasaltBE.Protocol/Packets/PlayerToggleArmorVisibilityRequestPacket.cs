using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(364)]
public sealed class PlayerToggleArmorVisibilityRequestPacket : DataPacket {
    public bool HideArmor;

    public override void Deserialize(ref BinaryReader reader) {
        HideArmor = reader.ReadBool();
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteBool(HideArmor);
    }
}
