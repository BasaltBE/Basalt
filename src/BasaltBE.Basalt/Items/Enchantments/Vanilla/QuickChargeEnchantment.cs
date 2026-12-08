using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class QuickChargeEnchantment() : Enchantment(
    "minecraft:quick_charge", 3, EnchantmentPalette.IsCrossbow, (short)EnchantType.QuickCharge, 2
) {
    internal static int ChargeTicks(ItemStack crossbow) {
        int level = Math.Clamp(crossbow.GetEnchantmentLevel(EnchantmentPalette.QuickCharge), 0, 3);
        return 25 - level * 5;
    }
}
