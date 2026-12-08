using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class SignedChat : DataType {
    public string KeyId = string.Empty;
    public string SenderId = string.Empty;
    public string MessageId = string.Empty;
    public string ScanText = string.Empty;
    public string RedactedText = string.Empty;
    public string AuthorName = string.Empty;
    public string Signature = string.Empty;

    public override void Read(ref BinaryReader reader) {
        KeyId = reader.ReadVarString();
        SenderId = reader.ReadVarString();
        MessageId = reader.ReadVarString();
        ScanText = reader.ReadVarString();
        RedactedText = reader.ReadVarString();
        AuthorName = reader.ReadVarString();
        Signature = reader.ReadVarString();
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(KeyId);
        writer.WriteVarString(SenderId);
        writer.WriteVarString(MessageId);
        writer.WriteVarString(ScanText);
        writer.WriteVarString(RedactedText);
        writer.WriteVarString(AuthorName);
        writer.WriteVarString(Signature);
    }
}
