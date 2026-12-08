using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class TransferPlayerUIOptions : DataType {
    public string? TitleText;
    public string? BodyText;
    public bool? TitleVisible;
    public bool? BodyVisible;
    public string? CancelButtonText;
    public bool? CancelButtonVisible;
    public float? CancelButtonDelaySeconds;

    public override void Read(ref BinaryReader reader) {
        TitleText = reader.ReadBool() ? reader.ReadVarString() : null;
        BodyText = reader.ReadBool() ? reader.ReadVarString() : null;
        TitleVisible = reader.ReadBool() ? reader.ReadBool() : null;
        BodyVisible = reader.ReadBool() ? reader.ReadBool() : null;
        CancelButtonText = reader.ReadBool() ? reader.ReadVarString() : null;
        CancelButtonVisible = reader.ReadBool() ? reader.ReadBool() : null;
        CancelButtonDelaySeconds = reader.ReadBool() ? reader.ReadF32(true) : null;
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteBool(TitleText is not null);
        if (TitleText is string titleText) writer.WriteVarString(titleText);
        writer.WriteBool(BodyText is not null);
        if (BodyText is string bodyText) writer.WriteVarString(bodyText);
        writer.WriteBool(TitleVisible is not null);
        if (TitleVisible is bool titleVisible) writer.WriteBool(titleVisible);
        writer.WriteBool(BodyVisible is not null);
        if (BodyVisible is bool bodyVisible) writer.WriteBool(bodyVisible);
        writer.WriteBool(CancelButtonText is not null);
        if (CancelButtonText is string cancelButtonText) writer.WriteVarString(cancelButtonText);
        writer.WriteBool(CancelButtonVisible is not null);
        if (CancelButtonVisible is bool cancelButtonVisible) writer.WriteBool(cancelButtonVisible);
        writer.WriteBool(CancelButtonDelaySeconds is not null);
        if (CancelButtonDelaySeconds is float cancelButtonDelaySeconds) writer.WriteF32(cancelButtonDelaySeconds, true);
    }
}
