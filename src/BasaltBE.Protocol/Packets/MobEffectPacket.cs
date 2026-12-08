using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(28)]
public sealed class MobEffectPacket : DataPacket {
    public ulong TargetRuntimeId;
    public MobEffectEvent Event;
    public int EffectId;
    public int Amplifier;
    public bool ShowParticles;
    public int DurationTicks;
    public ulong Tick;
    public bool Ambient;

    public override void Deserialize(ref BinaryReader reader) {
        TargetRuntimeId = reader.ReadVarULong();
        Event = (MobEffectEvent)reader.ReadUInt8();
        EffectId = reader.ReadZigZag();
        Amplifier = reader.ReadZigZag();
        ShowParticles = reader.ReadBool();
        DurationTicks = reader.ReadZigZag();
        Tick = reader.ReadVarULong();
        Ambient = reader.ReadBool();
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteVarULong(TargetRuntimeId);
        writer.WriteUInt8((byte)Event);
        writer.WriteZigZag(EffectId);
        writer.WriteZigZag(Amplifier);
        writer.WriteBool(ShowParticles);
        writer.WriteZigZag(DurationTicks);
        writer.WriteVarULong(Tick);
        writer.WriteBool(Ambient);
    }
}
