using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class SignedAudioContent : DataType {
    public string CompactJwt = string.Empty;

    public override void Read(ref BinaryReader reader) {
        CompactJwt = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(CompactJwt);
    }
}
