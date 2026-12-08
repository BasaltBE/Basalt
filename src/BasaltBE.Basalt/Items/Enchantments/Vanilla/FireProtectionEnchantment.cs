using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class FireProtectionEnchantment() : Enchantment(
    "minecraft:fire_protection", 4, static item => item.ArmorSlot is not null, (short)EnchantType.FireProtection, 2,
    "minecraft:protection", "minecraft:blast_protection", "minecraft:projectile_protection"
) {
    internal static void OnHurt(ItemStack item, ref EnchantHurtContext context) {
        FireProtectionEnchantment enchantment = EnchantmentPalette.FireProtection;
        if (context.Cause is (EntityDamageCause.Fire or EntityDamageCause.FireTick or EntityDamageCause.Lava or EntityDamageCause.Magma) &&
            enchantment.AppliesTo(item.Type))
            context.ProtectionPoints += item.GetEnchantmentLevel(enchantment) * 2;
    }

    internal static int OnIgnite(EntityContainer armor, int ticks) {
        FireProtectionEnchantment enchantment = EnchantmentPalette.FireProtection;
        int levels = 0;
        for (int slot = 0; slot < armor.ContainerSize; slot++) {
            if (armor.GetItem(slot) is { } item && enchantment.AppliesTo(item.Type))
                levels += item.GetEnchantmentLevel(enchantment);
        }

        return (int)(ticks * Math.Max(0, 1 - levels * 0.15));
    }
}
