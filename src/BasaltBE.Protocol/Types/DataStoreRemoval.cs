using Basalt.Binary;
using BasaltBE.Protocol.Enums;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class DataStoreRemoval : DataStoreEntry {
    public override DataStoreEntryKind Kind => DataStoreEntryKind.Removal;

    public override void Read(ref BinaryReader reader) => VariableName = ReadName(ref reader);

    public override void Write(ref BinaryWriter writer) => writer.WriteVarString(VariableName);
}
