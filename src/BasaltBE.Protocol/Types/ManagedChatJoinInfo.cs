using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class ManagedChatJoinInfo : DataType {
    public bool Enabled;

    public override void Read(ref BinaryReader reader) {
        Enabled = reader.ReadBool();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteBool(Enabled);
    }
}
