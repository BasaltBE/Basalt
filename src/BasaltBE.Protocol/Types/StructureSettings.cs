using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class StructureSettings : DataType {
    public string PaletteName = string.Empty;
    public bool IgnoreEntities;
    public bool IgnoreBlocks;
    public bool AllowNonTickingChunks;
    public BlockPos Size = new();
    public BlockPos Offset = new();
    public long LastEditPlayer;
    public byte Rotation;
    public byte Mirror;
    public byte AnimationMode;
    public float AnimationSeconds;
    public float Integrity;
    public uint IntegritySeed;
    public Vec3 RotationPivot = new();

    public override void Read(ref BinaryReader reader) {
        PaletteName = reader.ReadVarString();
        IgnoreEntities = reader.ReadBool();
        IgnoreBlocks = reader.ReadBool();
        AllowNonTickingChunks = reader.ReadBool();
        Size.Read(ref reader);
        Offset.Read(ref reader);
        LastEditPlayer = reader.ReadZigZong();
        Rotation = reader.ReadUInt8();
        Mirror = reader.ReadUInt8();
        AnimationMode = reader.ReadUInt8();
        AnimationSeconds = reader.ReadF32(true);
        Integrity = reader.ReadF32(true);
        IntegritySeed = reader.ReadUInt32(true);
        RotationPivot.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(PaletteName);
        writer.WriteBool(IgnoreEntities);
        writer.WriteBool(IgnoreBlocks);
        writer.WriteBool(AllowNonTickingChunks);
        Size.Write(ref writer);
        Offset.Write(ref writer);
        writer.WriteZigZong(LastEditPlayer);
        writer.WriteUInt8(Rotation);
        writer.WriteUInt8(Mirror);
        writer.WriteUInt8(AnimationMode);
        writer.WriteF32(AnimationSeconds, true);
        writer.WriteF32(Integrity, true);
        writer.WriteUInt32(IntegritySeed, true);
        RotationPivot.Write(ref writer);
    }
}
