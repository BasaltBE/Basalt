using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(78)]
public sealed class CommandBlockUpdatePacket : DataPacket {
    public ulong TargetRuntimeId;
    public BlockCommandData? BlockTarget;
    public string Command = string.Empty;
    public string LastOutput = string.Empty;
    public string Name = string.Empty;
    public string FilteredName = string.Empty;
    public bool TrackOutput;
    public int TickDelay;
    public bool ExecuteOnFirstTick;
    public bool LastOutputIsRawMessage;

    public override void Deserialize(ref BinaryReader reader) {
        uint target = reader.ReadVarUInt();
        if (target == 0) {
            BlockTarget = null;
            TargetRuntimeId = reader.ReadVarULong();
        } else if (target == 1) {
            TargetRuntimeId = 0;
            BlockTarget = new BlockCommandData();
            BlockTarget.Read(ref reader);
        } else {
            throw new InvalidDataException("Invalid command block target.");
        }

        Command = reader.ReadVarString();
        LastOutput = reader.ReadVarString();
        Name = reader.ReadVarString();
        FilteredName = reader.ReadVarString();
        TrackOutput = reader.ReadBool();
        TickDelay = reader.ReadInt32(true);
        ExecuteOnFirstTick = reader.ReadBool();
        LastOutputIsRawMessage = reader.ReadBool();
    }

    public override void Serialize(ref BinaryWriter writer) {
        writer.WriteVarUInt(BlockTarget is null ? 0u : 1u);
        if (BlockTarget is null) writer.WriteVarULong(TargetRuntimeId);
        else BlockTarget.Write(ref writer);

        writer.WriteVarString(Command);
        writer.WriteVarString(LastOutput);
        writer.WriteVarString(Name);
        writer.WriteVarString(FilteredName);
        writer.WriteBool(TrackOutput);
        writer.WriteInt32(TickDelay, true);
        writer.WriteBool(ExecuteOnFirstTick);
        writer.WriteBool(LastOutputIsRawMessage);
    }
}
