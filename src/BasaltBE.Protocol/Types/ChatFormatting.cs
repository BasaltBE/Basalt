using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class ChatFormatting : DataType {
    public string? NamePrefix;
    public string? NamePostfix;
    public string? MessagePrefix;
    public string? MessagePostfix;

    public override void Read(ref BinaryReader reader) {
        NamePrefix = reader.ReadBool() ? reader.ReadVarString() : null;
        NamePostfix = reader.ReadBool() ? reader.ReadVarString() : null;
        MessagePrefix = reader.ReadBool() ? reader.ReadVarString() : null;
        MessagePostfix = reader.ReadBool() ? reader.ReadVarString() : null;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteBool(NamePrefix is not null);
        if (NamePrefix is string namePrefix) writer.WriteVarString(namePrefix);
        writer.WriteBool(NamePostfix is not null);
        if (NamePostfix is string namePostfix) writer.WriteVarString(namePostfix);
        writer.WriteBool(MessagePrefix is not null);
        if (MessagePrefix is string messagePrefix) writer.WriteVarString(messagePrefix);
        writer.WriteBool(MessagePostfix is not null);
        if (MessagePostfix is string messagePostfix) writer.WriteVarString(messagePostfix);
    }
}
