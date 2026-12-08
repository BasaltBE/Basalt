using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class FeatherFallingEnchantment() : Enchantment(
    "minecraft:feather_falling", 4, static item => item.ArmorSlot == ArmorSlot.Feet, (short)EnchantType.FeatherFalling, 1
) {
    internal static void OnHurt(ItemStack item, ref EnchantHurtContext context) {
        if (context.Cause == EntityDamageCause.Fall && item.Type.ArmorSlot == ArmorSlot.Feet)
            context.ProtectionPoints += item.GetEnchantmentLevel(EnchantmentPalette.FeatherFalling) * 3;
    }
}
