using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class StructureEditorData : DataType {
    public RedactableString Name = new();
    public string DataField = string.Empty;
    public bool IncludePlayers;
    public bool ShowBoundingBox;
    public int StructureBlockType;
    public StructureSettings Settings = new();
    public byte RedstoneSaveMode;

    public override void Read(ref BinaryReader reader) {
        Name.Read(ref reader);
        DataField = reader.ReadVarString();
        IncludePlayers = reader.ReadBool();
        ShowBoundingBox = reader.ReadBool();
        StructureBlockType = reader.ReadZigZag();
        Settings.Read(ref reader);
        RedstoneSaveMode = reader.ReadUInt8();
    }

    public override void Write(ref BinaryWriter writer) {
        Name.Write(ref writer);
        writer.WriteVarString(DataField);
        writer.WriteBool(IncludePlayers);
        writer.WriteBool(ShowBoundingBox);
        writer.WriteZigZag(StructureBlockType);
        Settings.Write(ref writer);
        writer.WriteUInt8(RedstoneSaveMode);
    }
}
