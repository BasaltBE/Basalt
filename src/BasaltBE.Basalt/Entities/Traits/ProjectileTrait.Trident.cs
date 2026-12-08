using System.Numerics;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Enchantments;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Nbt.Types;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

public sealed partial class ProjectileTrait {
    private ItemStack? trident;
    private string? tridentOwnerXuid;
    private int loyalty;
    private bool tridentHit;
    private bool returningTrident;
    private float tridentReturnSpeed;

    internal void SetTrident(ItemStack item, Entity? shooter) {
        trident = item;
        loyalty = Math.Clamp(item.GetEnchantmentLevel(EnchantmentPalette.Loyalty), 0, 3);
        tridentOwnerXuid = (shooter as Player)?.Xuid;
        Entity.SetFlag(ActorFlag.Enchanted, item.Enchanted);
    }

    private void ReadTrident(CompoundTag tag) {
        if (ItemPalette.Find("minecraft:trident") is not { } type) return;

        CompoundTag? stored = tag.Get<CompoundTag>("Trident");
        SetTrident(new ItemStack(type, metadata: unchecked((ushort)(stored?.Get<ShortTag>("Damage")?.Value ?? 0)),
            nbt: stored?.Get<CompoundTag>("tag")), null);
        tridentHit = tag.Get<ByteTag>("DealtDamage") is { Value: not 0 };
        tridentOwnerXuid = tag.Get<StringTag>("OwnerXuid")?.Value;
    }

    private void WriteTrident(CompoundTag tag) {
        ItemStack thrown = trident!;
        CompoundTag stored = new();
        stored.Add("Name", new StringTag { Value = thrown.Type.Identifier });
        stored.Add("Count", new ByteTag { Value = 1 });
        stored.Add("Damage", new ShortTag { Value = unchecked((short)thrown.Metadata) });
        if (thrown.Nbt is { } data) stored.Add("tag", data);

        tag.Add("Trident", stored);
        tag.Add("DealtDamage", new ByteTag { Value = tridentHit ? (byte)1 : (byte)0 });
        if (tridentOwnerXuid is { } xuid) tag.Add("OwnerXuid", new StringTag { Value = xuid });
    }

    private void ChannelLightningRod(Dimension dimension, (int X, int Y, int Z) hit) {
        if (!dimension.Thundering || trident!.GetEnchantmentLevel(EnchantmentPalette.Channeling) <= 0 ||
            dimension.GetPermutation(hit.X, hit.Y, hit.Z).Identifier != "minecraft:lightning_rod" ||
            !dimension.OpenToSky(hit.X, hit.Y + 1, hit.Z))
            return;

        LightningStrikeTrait.Strike(dimension,
            new Vec3 { X = hit.X + 0.5f, Y = hit.Y + 1, Z = hit.Z + 0.5f },
            owner?.SpawnedDimension == dimension ? owner : Entity, channeled: true);
    }

    private void HitWithTrident(Dimension dimension, Entity target, Vector3 velocity) {
        tridentHit = true;
        Entity source = owner?.SpawnedDimension == dimension ? owner : Entity;
        int impaling = trident!.GetEnchantmentLevel(EnchantmentPalette.Impaling);
        float hitDamage = damage + (impaling > 0 && dimension.Wet(target) ? impaling * 2.5f : 0);
        target.GetTrait<EntityHealthTrait>()?.ApplyDamage(
            hitDamage, EntityDamageCause.Projectile, source, projectileMotion: velocity, ignitionTicks: 0);

        if (dimension.Thundering && dimension.OpenToSky(target) &&
            trident.GetEnchantmentLevel(EnchantmentPalette.Channeling) > 0)
            LightningStrikeTrait.Strike(dimension, target.Position, source, channeled: true);

        ProjectileSound(dimension, "item.trident.hit");
        movement!.Motion.X = velocity.X * -0.01f;
        movement.Motion.Y = velocity.Y * -0.1f;
        movement.Motion.Z = velocity.Z * -0.01f;
    }

    private void ReturnTrident(Dimension dimension, Player player) {
        if (!returningTrident) {
            returningTrident = true;
            tridentReturnSpeed = 0;
            Entity.Flags.OwnerUniqueId = player.UniqueId;
            Entity.SetFlag(ActorFlag.ReturnTrident, true);
            Entity.SetFlag(ActorFlag.HasGravity, false);
            Entity.SetFlag(ActorFlag.HasCollision, false);
            dimension.Broadcast(new PlaySoundPacket {
                Name = "item.trident.return",
                Position = player.Position
            }, player.Position);
        }

        Vector3 offset = new(player.Position.X - Entity.Position.X,
            player.Position.Y + player.HeadOffset - Entity.Position.Y, player.Position.Z - Entity.Position.Z);
        if (offset.LengthSquared() <= 1) {
            if (Pickup && player.GetTrait<PlayerInventoryTrait>() is { } inventory &&
                inventory.Inventory.AddItem(trident!) is { } remaining)
                new ItemEntity(remaining, player, randomly: false).Spawn(dimension);

            Remove();
            return;
        }

        Vec3 motion = movement!.Motion;
        float distance = offset.Length();
        tridentReturnSpeed = tridentReturnSpeed * 0.95f + 0.05f * loyalty;
        Vector3 velocity = offset * (Math.Min(tridentReturnSpeed, distance) / distance);

        motion.X = velocity.X;
        motion.Y = velocity.Y;
        motion.Z = velocity.Z;
        Entity.Position.X += velocity.X;
        Entity.Position.Y += velocity.Y;
        Entity.Position.Z += velocity.Z;
        FaceMotion(velocity);
        Entity.OnMove();
    }
}
