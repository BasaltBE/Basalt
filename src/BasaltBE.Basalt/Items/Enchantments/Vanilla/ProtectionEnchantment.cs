using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class ProtectionEnchantment() : Enchantment(
    "minecraft:protection", 4, static item => item.ArmorSlot is not null, (short)EnchantType.Protection, 1,
    "minecraft:fire_protection", "minecraft:blast_protection", "minecraft:projectile_protection"
) {
    internal static void OnHurt(ItemStack item, ref EnchantHurtContext context) {
        if (item.Type.ArmorSlot is null || context.Cause is EntityDamageCause.Starvation or EntityDamageCause.Void)
            return;

        context.ProtectionPoints += item.GetEnchantmentLevel(EnchantmentPalette.Protection);
    }
}
