using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class LureEnchantment() : Enchantment(
    "minecraft:lure", 3, EnchantmentPalette.IsFishingRod, (short)EnchantType.Lure, 2
) {
    internal static int OnCast(ItemStack rod) =>
        100 * Math.Min(EnchantmentPalette.Lure.MaximumLevel, rod.GetEnchantmentLevel(EnchantmentPalette.Lure));
}
