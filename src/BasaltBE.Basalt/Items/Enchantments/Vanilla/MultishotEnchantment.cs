using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class MultishotEnchantment() : Enchantment(
    "minecraft:multishot", 1, EnchantmentPalette.IsCrossbow, (short)EnchantType.Multishot, 4, "minecraft:piercing"
) {
    internal static int ShotCount(ItemStack crossbow) => crossbow.GetEnchantmentLevel(EnchantmentPalette.Multishot) > 0 ? 3 : 1;
}
