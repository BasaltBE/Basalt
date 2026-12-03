using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(85)]
public sealed class TransferPacket : DataPacket {
    public string ServerAddress = string.Empty;
    public ushort ServerPort;
    public bool ReloadWorld;
    public GatheringsConfigurationJoinInfo? Gathering;
    public TransferPlayerUIOptions? TransferSettings;

    public override void Deserialize(ref BinaryReader reader) {
        ServerAddress = reader.ReadVarString();
        ServerPort = reader.ReadUInt16(true);
        ReloadWorld = reader.ReadBool();
        Gathering = reader.ReadBool() ? new GatheringsConfigurationJoinInfo() : null;
        Gathering?.Read(ref reader);
        TransferSettings = reader.ReadBool() ? new TransferPlayerUIOptions() : null;
        TransferSettings?.Read(ref reader);
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteVarString(ServerAddress);
        writer.WriteUInt16(ServerPort, true);
        writer.WriteBool(ReloadWorld);
        writer.WriteBool(Gathering is not null);
        if (Gathering is GatheringsConfigurationJoinInfo gathering) gathering.Write(ref writer);
        writer.WriteBool(TransferSettings is not null);
        if (TransferSettings is TransferPlayerUIOptions transferSettings) transferSettings.Write(ref writer);
    }
}
