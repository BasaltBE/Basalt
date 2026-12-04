using System.Numerics;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Types;
using BasaltBE.Basalt.Events.Players;
using BasaltBE.Basalt.Geometry;
using BasaltBE.Basalt.Items;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Enchantments;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Traits;

public sealed partial class PlayerInventoryTrait {
    private const ulong TridentChargeTicks = 10;
    private ItemStack? chargingTrident;
    private HandSlot chargingTridentHand;
    private ulong tridentStartTick;
    private ulong riptideEndTick;
    private Vector3 riptidePosition;
    private ItemStack? riptideTrident;

    internal void StartTrident(Player player, ItemStack trident, HandSlot hand = HandSlot.Mainhand) {
        if (chargingTrident is not null || player.Dead || player.Disposed ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative) ||
            !ReferenceEquals(GetHeldItem(hand), trident) ||
            !player.Abilities.Get(PlayerAbility.InstantBuild) && trident.Damage >= trident.Type.MaxDurability - 1 ||
            trident.GetEnchantmentLevel(EnchantmentPalette.Riptide) > 0 && !player.Dimension.Wet(player))
            return;

        chargingTrident = trident;
        chargingTridentHand = hand;
        tridentStartTick = player.SimulationAge;
        player.SetFlag(ActorFlag.UsingItem, true);
    }

    private void StopTrident() {
        if (chargingTrident is null) return;

        chargingTrident = null;
        Entity.SetFlag(ActorFlag.UsingItem, false);
    }

    internal void ReleaseTrident(Player player, HandSlot hand, ItemStack trident) {
        if (!ReferenceEquals(chargingTrident, trident) || chargingTridentHand != hand) return;

        StopTrident();
        if (player.SimulationAge - tridentStartTick < TridentChargeTicks || player.Dead || player.Disposed ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative) ||
            trident.Container is not { } container)
            return;

        int slot = trident.Slot;
        bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
        int riptide = Math.Clamp(trident.GetEnchantmentLevel(EnchantmentPalette.Riptide), 0, 3);
        if (!creative && trident.Damage >= trident.Type.MaxDurability - 1 ||
            riptide > 0 && (!player.Dimension.Wet(player) || player.Flags.Get(ActorFlag.Riding) ||
                player.Movement is null))
            return;

        int wear = 1;
        if (player.Network.Server.Events.HasSubscribers<PlayerItemUseEvent>()) {
            PlayerItemUseEvent use = new(player, trident, PlayerItemUseAction.Release, 1);
            player.Network.Server.Events.Emit(use);
            if (use.IsCanceled() || player.Dead || player.Disposed || !ReferenceEquals(GetHeldItem(hand), trident))
                return;
            wear = use.DurabilityDamage;
        }

        if (!creative && trident.Damage + (long)wear >= trident.Type.MaxDurability) return;
        if (!creative) trident.DamageDurability(wear, DurabilityCause.AttackEntity);

        Vec3 forward = player.GetLookDirection();
        if (riptide > 0 && player.Movement is { } movement) {
            float speed = 3f * (1 + riptide) / 4f;
            Vector3 motion = movement.CombatMotion + new Vector3(forward.X, forward.Y, forward.Z) * speed;
            if (movement.VerticalCollision) motion.Y = Math.Max(motion.Y, 0.6f);
            movement.ApplyCombatMotion(player.Dimension, new SetActorMotionPacket {
                TargetRuntimeId = player.RuntimeId,
                Motion = new Vec3 { X = motion.X, Y = motion.Y, Z = motion.Z }
            });
            riptideEndTick = player.SimulationAge + 20;
            riptidePosition = new(player.Position.X, player.Position.Y, player.Position.Z);
            riptideTrident = trident;
            player.SetFlag(ActorFlag.DamageNearbyMobs, true);
        } else {
            ItemStack? thrown = creative ? trident.Clone(1) : container.TakeItem(slot);
            if (thrown is null) return;

            player.Dimension.LaunchProjectile("minecraft:thrown_trident", player, new Vec3 {
                X = player.Position.X + forward.X * 0.16f,
                Y = player.Position.Y + player.HeadOffset - 0.1f + forward.Y * 0.16f,
                Z = player.Position.Z + forward.Z * 0.16f
            }, new Vec3 { X = forward.X * 2.5f, Y = forward.Y * 2.5f, Z = forward.Z * 2.5f },
                new ProjectileLaunchOptions { Damage = 8, Pickup = !creative, Trident = thrown });
        }

        player.Dimension.Broadcast(new PlaySoundPacket {
            Name = riptide > 0 ? $"item.trident.riptide_{riptide}" : "item.trident.throw",
            Position = player.Position
        }, player.Position);
    }

    private void UpdateRiptide(Player player) {
        if (player.Dead || player.Disposed || player.SimulationAge >= riptideEndTick) {
            StopRiptide();
            return;
        }

        Vector3 position = new(player.Position.X, player.Position.Y, player.Position.Z);
        Vector3 previous = riptidePosition;
        riptidePosition = position;
        if (position == previous) return;

        Vector3 start = previous + new Vector3(0, 0.6f, 0);
        Vector3 end = position + new Vector3(0, 0.6f, 0);
        if (Vector3.DistanceSquared(start, end) > 36) {
            StopRiptide();
            return;
        }

        int minX = (int)MathF.Floor(Math.Min(start.X, end.X) - 1) >> 3;
        int maxX = (int)MathF.Floor(Math.Max(start.X, end.X) + 1) >> 3;
        int minZ = (int)MathF.Floor(Math.Min(start.Z, end.Z) - 1) >> 3;
        int maxZ = (int)MathF.Floor(Math.Max(start.Z, end.Z) + 1) >> 3;
        float nearest = float.PositiveInfinity;
        EntityHealthTrait? hit = null;
        for (int x = minX; x <= maxX; x++) {
            for (int z = minZ; z <= maxZ; z++) {
                foreach (Entity target in player.Dimension.EntityIndex.GetCellEntities(x, z)) {
                    if (ReferenceEquals(target, player) || target.Dead ||
                        target is Player { GameType: GameType.Spectator } ||
                        target.GetTrait<EntityHealthTrait>() is not { } health)
                        continue;

                    float width = target.CollisionWidth * 0.5f + 0.3f;
                    AxisAlignedBox bounds = new(
                        new Vector3(target.Position.X - width, target.Position.Y - 0.3f, target.Position.Z - width),
                        new Vector3(target.Position.X + width, target.Position.Y + target.GetCollisionHeight() + 0.3f,
                            target.Position.Z + width)
                    );
                    if (!bounds.IntersectsSegment(start, end, out float time, out _) || time >= nearest) continue;

                    nearest = time;
                    hit = health;
                }
            }
        }

        if (hit is null) return;

        int impaling = riptideTrident!.GetEnchantmentLevel(EnchantmentPalette.Impaling);
        float damage = 8 + (impaling > 0 && player.Dimension.Wet(hit.Entity) ? impaling * 2.5f : 0);
        StopRiptide();
        hit.ApplyDamage(damage, EntityDamageCause.Entity, player);
    }

    private void StopRiptide() {
        if (riptideTrident is null) return;

        riptideTrident = null;
        Entity.SetFlag(ActorFlag.DamageNearbyMobs, false);
    }
}
