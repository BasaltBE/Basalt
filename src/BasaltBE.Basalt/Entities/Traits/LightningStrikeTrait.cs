using BasaltBE.Basalt.Blocks.Traits;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

internal sealed class LightningStrikeTrait(Entity entity) : EntityTrait(entity) {
    public override void Tick() {
        if (Entity.SimulationAge >= 8) Entity.Despawn();
    }

    internal static void Strike(Dimension dimension, Vec3 position, Entity? source = null, bool channeled = false) {
        dimension.World?.CheckOwnership();
        Entity bolt = new("minecraft:lightning_bolt") { Persistent = false };
        bolt.Position.X = position.X;
        bolt.Position.Y = position.Y;
        bolt.Position.Z = position.Z;
        bolt.AddTrait(new LightningStrikeTrait(bolt));
        bolt.Spawn(dimension);

        dimension.Broadcast(new PlaySoundPacket {
            Name = channeled ? "item.trident.thunder" : "ambient.weather.thunder",
            Position = bolt.Position
        }, bolt.Position);

        int blockX = (int)MathF.Floor(position.X);
        int blockY = (int)MathF.Floor(position.Y);
        int blockZ = (int)MathF.Floor(position.Z);
        var rod = dimension.GetLoadedPermutation(blockX, blockY, blockZ);
        if (rod?.Identifier != "minecraft:lightning_rod") {
            blockY--;
            rod = dimension.GetLoadedPermutation(blockX, blockY, blockZ);
        }

        if (rod?.Identifier == "minecraft:lightning_rod")
            LightningRodTrait.Power(dimension, blockX, blockY, blockZ, rod);

        int minX = (int)MathF.Floor(position.X - 3) >> 3;
        int maxX = (int)MathF.Floor(position.X + 3) >> 3;
        int minZ = (int)MathF.Floor(position.Z - 3) >> 3;
        int maxZ = (int)MathF.Floor(position.Z + 3) >> 3;
        List<Entity> targets = [];
        for (int x = minX; x <= maxX; x++) {
            for (int z = minZ; z <= maxZ; z++) targets.AddRange(dimension.EntityIndex.GetCellEntities(x, z));
        }

        foreach (Entity target in targets) {
            if (target.Dead || target.SpawnedDimension != dimension ||
                MathF.Abs(target.Position.X - position.X) > 3 || MathF.Abs(target.Position.Z - position.Z) > 3 ||
                target.Position.Y < position.Y - 3 || target.Position.Y > position.Y + 9 ||
                target.GetTrait<EntityHealthTrait>() is not { } health)
                continue;

            health.ApplyDamage(5, EntityDamageCause.Lightning, source ?? bolt, ignitionTicks: 160);
        }
    }
}
