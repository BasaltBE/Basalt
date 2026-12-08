using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class SoundAttachOptions : DataType {
    public ulong ActorRuntimeId;

    public override void Read(ref BinaryReader reader) => ActorRuntimeId = reader.ReadVarULong();

    public override void Write(ref BinaryWriter writer) => writer.WriteVarULong(ActorRuntimeId);
}
