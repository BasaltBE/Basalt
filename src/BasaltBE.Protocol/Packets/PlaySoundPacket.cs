using BasaltBE.Protocol.Attributes;
using BasaltBE.Protocol.Types;
using BinaryReader = Basalt.Binary.BinaryReader;
using BinaryWriter = Basalt.Binary.BinaryWriter;

namespace BasaltBE.Protocol.Packets;

[PacketId(86)]
public sealed class PlaySoundPacket : DataPacket {
    public PlaySoundData Sound = new();
    public string Name { get => Sound.Name; set => Sound.Name = value; }
    public Vec3 Position { get => Sound.Position; set => Sound.Position = value; }
    public float Volume { get => Sound.Volume; set => Sound.Volume = value; }
    public float Pitch { get => Sound.Pitch; set => Sound.Pitch = value; }
    public int LoopCount { get => Sound.LoopCount; set => Sound.LoopCount = value; }
    public bool BypassListenerRangeCheck { get => Sound.BypassListenerRangeCheck; set => Sound.BypassListenerRangeCheck = value; }
    public ulong? ServerSoundHandle { get => Sound.ServerSoundHandle; set => Sound.ServerSoundHandle = value; }
    public float? PlaybackPositionSeconds { get => Sound.PlaybackPositionSeconds; set => Sound.PlaybackPositionSeconds = value; }
    public float? StartDelaySeconds { get => Sound.StartDelaySeconds; set => Sound.StartDelaySeconds = value; }
    public SoundAttachOptions? AttachOptions { get => Sound.AttachOptions; set => Sound.AttachOptions = value; }

    public override void Deserialize(ref BinaryReader reader) => Sound.Read(ref reader);

    public override void Serialize(ref BinaryWriter writer) => Sound.Write(ref writer);
}
