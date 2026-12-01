using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class PiercingEnchantment() : Enchantment(
    "minecraft:piercing", 4, EnchantmentPalette.IsCrossbow, (short)EnchantType.Piercing, 1, "minecraft:multishot"
) {
    internal static int OnShootCrossbow(ItemStack crossbow) => Math.Clamp(crossbow.GetEnchantmentLevel(EnchantmentPalette.Piercing), 0, 4);
}
