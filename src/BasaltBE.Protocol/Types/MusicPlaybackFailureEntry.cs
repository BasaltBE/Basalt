using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class MusicPlaybackFailureEntry : DataType {
    public string State = string.Empty;
    public string Description = string.Empty;

    public override void Read(ref BinaryReader reader) {
        State = reader.ReadVarString();
        Description = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(State);
        writer.WriteVarString(Description);
    }
}
