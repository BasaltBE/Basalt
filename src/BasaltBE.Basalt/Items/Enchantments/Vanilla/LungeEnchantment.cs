using System.Numerics;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class LungeEnchantment() : Enchantment(
    "minecraft:lunge", 3, EnchantmentPalette.IsSpear, (short)EnchantType.Lunge, 2
) {
    internal static void OnJab(Player player, ItemStack item) {
        LungeEnchantment enchantment = EnchantmentPalette.Lunge;
        if (!enchantment.AppliesTo(item.Type) ||
            player.Dead || player.Disposed || player.Flags.Get(ActorFlag.Riding) ||
            player.Flags.Get(ActorFlag.Gliding) || player.Abilities.Get(PlayerAbility.Flying) ||
            player.GameType is not (GameType.Survival or GameType.Adventure or GameType.Creative) ||
            player.GetTrait<PlayerInventoryTrait>() is not { } inventory ||
            !ReferenceEquals(inventory.Inventory.GetItem(inventory.SelectedSlot), item) ||
            player.SimulationAge < inventory.NextLungeTick ||
            player.GetTrait<EntityMovementTrait>() is not { } movement)
            return;

        int level = Math.Min(item.GetEnchantmentLevel(enchantment), enchantment.MaximumLevel);
        if (level <= 0 || player.GetFluidContact().WaterDepth > 0) return;

        bool creative = player.Abilities.Get(PlayerAbility.InstantBuild);
        PlayerHungerTrait? hunger = player.GetTrait<PlayerHungerTrait>();
        if (!creative && (hunger is null || hunger.Hunger < 7)) return;

        Vec3 direction = player.GetLookDirection();
        float impulse = 0.458f * level;
        Vector3 motion = movement.CombatMotion;
        inventory.NextLungeTick = player.SimulationAge + 10;
        movement.ApplyCombatMotion(player.Dimension, new SetActorMotionPacket {
            TargetRuntimeId = player.RuntimeId,
            Motion = new Vec3 {
                X = motion.X + direction.X * impulse,
                Y = motion.Y,
                Z = motion.Z + direction.Z * impulse
            }
        });

        if (!creative) {
            hunger!.AddExhaustion(4 * level);
            item.DamageDurability(1, DurabilityCause.AttackEntity);
        }
    }
}
