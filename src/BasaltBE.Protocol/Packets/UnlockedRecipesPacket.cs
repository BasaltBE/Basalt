using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(199)]
public sealed class UnlockedRecipesPacket : DataPacket {
    public UnlockedRecipesPacketType Type;
    public string[] Recipes = [];

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteUInt32((uint)Type, true);
        writer.WriteVarUInt((uint)Recipes.Length);
        foreach (string recipe in Recipes) writer.WriteVarString(recipe);
    }

    public override void Deserialize(ref BinaryReader reader) {
        Type = (UnlockedRecipesPacketType)reader.ReadUInt32(true);
        uint count = reader.ReadVarUInt();
        Recipes = new string[checked((int)count)];
        for (int i = 0; i < Recipes.Length; i++) Recipes[i] = reader.ReadVarString();
    }
}
