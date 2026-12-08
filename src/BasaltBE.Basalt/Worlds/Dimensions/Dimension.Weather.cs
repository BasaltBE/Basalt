using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;

namespace BasaltBE.Basalt.Worlds.Dimensions;

public sealed partial class Dimension {
    internal bool Raining;
    internal bool Thundering;

    internal void SetWeather(bool rain, bool thunder) {
        World?.CheckOwnership();
        Raining = rain;
        Thundering = thunder;

        foreach (Player player in GetPlayers()) SendWeather(player);
    }

    internal void SendWeather(Player player) {
        player.SendPacket(new LevelEventPacket {
            EventId = (int)(Raining ? LevelEvent.StartRain : LevelEvent.StopRain), Data = Raining ? ushort.MaxValue : 0
        });
        player.SendPacket(new LevelEventPacket {
            EventId = (int)(Thundering ? LevelEvent.StartThunder : LevelEvent.StopThunder), Data = Thundering ? ushort.MaxValue : 0
        });
    }

    internal bool Wet(Entity entity) => entity.GetFluidContact().WaterDepth > 0 || Raining && OpenToSky(entity);

    internal bool OpenToSky(Entity entity) {
        return OpenToSky((int)MathF.Floor(entity.Position.X),
            (int)MathF.Floor(entity.Position.Y + entity.GetCollisionHeight()), (int)MathF.Floor(entity.Position.Z));
    }

    internal bool OpenToSky(int x, int y, int z) {
        if (GetChunk(x >> 4, z >> 4) is not { } chunk) return false;

        for (int height = Math.Max(y, MinimumY); height <= MaximumY; height++) {
            if (chunk.GetPermutation(x & 15, height, z & 15).GetCollisionInfo().Solid) return false;
        }

        return true;
    }
}
