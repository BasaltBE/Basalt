using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Types;

public sealed class PlaySoundData : DataType {
    public string Name = string.Empty;
    public Vec3 Position = new();
    public float Volume = 1;
    public float Pitch = 1;
    public int LoopCount;
    public bool BypassListenerRangeCheck;
    public ulong? ServerSoundHandle;
    public float? PlaybackPositionSeconds;
    public float? StartDelaySeconds;
    public SoundAttachOptions? AttachOptions;

    public override void Read(ref BinaryReader reader) {
        Name = reader.ReadVarString();
        Position.X = reader.ReadZigZag() / 8f;
        Position.Y = reader.ReadZigZag() / 8f;
        Position.Z = reader.ReadZigZag() / 8f;
        Volume = reader.ReadF32(true);
        Pitch = reader.ReadF32(true);
        LoopCount = reader.ReadZigZag();
        BypassListenerRangeCheck = reader.ReadBool();
        ServerSoundHandle = reader.ReadBool() ? reader.ReadUInt64(true) : null;
        PlaybackPositionSeconds = reader.ReadBool() ? reader.ReadF32(true) : null;
        StartDelaySeconds = reader.ReadBool() ? reader.ReadF32(true) : null;
        AttachOptions = reader.ReadBool() ? new SoundAttachOptions() : null;
        AttachOptions?.Read(ref reader);
    }

    public override void Write(ref BinaryWriter writer) {
        writer.WriteVarString(Name);
        writer.WriteZigZag((int)(Position.X * 8));
        writer.WriteZigZag((int)(Position.Y * 8));
        writer.WriteZigZag((int)(Position.Z * 8));
        writer.WriteF32(Volume, true);
        writer.WriteF32(Pitch, true);
        writer.WriteZigZag(LoopCount);
        writer.WriteBool(BypassListenerRangeCheck);
        writer.WriteBool(ServerSoundHandle.HasValue);
        if (ServerSoundHandle is ulong handle) writer.WriteUInt64(handle, true);
        writer.WriteBool(PlaybackPositionSeconds.HasValue);
        if (PlaybackPositionSeconds is float seconds) writer.WriteF32(seconds, true);
        writer.WriteBool(StartDelaySeconds.HasValue);
        if (StartDelaySeconds is float delay) writer.WriteF32(delay, true);
        writer.WriteBool(AttachOptions is not null);
        AttachOptions?.Write(ref writer);
    }
}
