using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Attributes;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(143)]
public sealed class NetworkSettingsPacket : DataPacket {
    public ushort CompressionThreshold;
    public PacketCompressionAlgorithm CompressionAlgorithm;
    public bool ClientThrottleEnabled;
    public byte ClientThrottleThreshold;
    public float ClientThrottleScalar;
    public SctpRecoveryProfile SctpRecoveryProfile;

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteUInt16(CompressionThreshold, true);
        writer.WriteUInt16((ushort)CompressionAlgorithm, true);
        writer.WriteBool(ClientThrottleEnabled);
        writer.WriteUInt8(ClientThrottleThreshold);
        writer.WriteF32(ClientThrottleScalar, true);
        writer.WriteUInt8((byte)SctpRecoveryProfile);
    }

    public override void Deserialize(ref BinaryReader reader) {
        CompressionThreshold = reader.ReadUInt16(true);
        CompressionAlgorithm = (PacketCompressionAlgorithm)reader.ReadUInt16(true);
        ClientThrottleEnabled = reader.ReadBool();
        ClientThrottleThreshold = reader.ReadUInt8();
        ClientThrottleScalar = reader.ReadF32(true);
        SctpRecoveryProfile = (SctpRecoveryProfile)reader.ReadUInt8();
    }
}
