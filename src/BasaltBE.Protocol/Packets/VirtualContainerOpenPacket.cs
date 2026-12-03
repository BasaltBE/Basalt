using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(366)]
public sealed class VirtualContainerOpenPacket : DataPacket {
    private const int MaximumSlots = 54;

    public byte ContainerId;
    public ulong SessionId;
    public string Title = string.Empty;
    public NetworkItemStackDescriptor[] Slots = [];

    public override void Deserialize(ref BinaryReader reader) {
        ContainerId = reader.ReadUInt8();
        SessionId = reader.ReadVarULong();
        Title = reader.ReadVarString();
        uint slotsCount = reader.ReadVarUInt();
        if (slotsCount is 0 or > MaximumSlots || slotsCount > reader.Remaining) throw new InvalidDataException("Invalid slots count.");
        Slots = new NetworkItemStackDescriptor[slotsCount];
        for (int i = 0; i < Slots.Length; i++) {
            Slots[i] = new();
            Slots[i].Read(ref reader);
        }
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteUInt8(ContainerId);
        writer.WriteVarULong(SessionId);
        writer.WriteVarString(Title);
        if (Slots.Length is 0 or > MaximumSlots) throw new InvalidDataException("Invalid slots count.");
        writer.WriteVarUInt((uint)Slots.Length);
        foreach (NetworkItemStackDescriptor entry in Slots) entry.Write(ref writer);
    }
}
