using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class LuckOfTheSeaEnchantment() : Enchantment(
    "minecraft:luck_of_the_sea", 3, EnchantmentPalette.IsFishingRod, (short)EnchantType.LuckOfTheSea, 2
) {
    internal static int OnCatch(ItemStack rod) =>
        Math.Min(EnchantmentPalette.LuckOfTheSea.MaximumLevel, rod.GetEnchantmentLevel(EnchantmentPalette.LuckOfTheSea));
}
