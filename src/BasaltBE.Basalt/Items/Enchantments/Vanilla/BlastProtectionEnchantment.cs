using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items.Containers;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class BlastProtectionEnchantment() : Enchantment(
    "minecraft:blast_protection", 4, static item => item.ArmorSlot is not null, (short)EnchantType.BlastProtection, 2,
    "minecraft:protection", "minecraft:fire_protection", "minecraft:projectile_protection"
) {
    internal static void OnHurt(ItemStack item, ref EnchantHurtContext context) {
        BlastProtectionEnchantment enchantment = EnchantmentPalette.BlastProtection;
        if (context.Cause is EntityDamageCause.Explosion && enchantment.AppliesTo(item.Type))
            context.ProtectionPoints += item.GetEnchantmentLevel(enchantment) * 2;
    }

    internal static float OnExplosionKnockback(EntityContainer armor, float impact) {
        BlastProtectionEnchantment enchantment = EnchantmentPalette.BlastProtection;
        int levels = 0;
        for (int slot = 0; slot < armor.ContainerSize; slot++) {
            if (armor.GetItem(slot) is { } item && enchantment.AppliesTo(item.Type))
                levels += item.GetEnchantmentLevel(enchantment);
        }

        return impact * (1 - Math.Min(1, levels * 0.15f));
    }
}
