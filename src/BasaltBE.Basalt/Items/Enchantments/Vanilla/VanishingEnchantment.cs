using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class VanishingEnchantment() : Enchantment(
    "minecraft:vanishing", 1, EnchantmentPalette.IsEnchantable, (short)EnchantType.CurseOfVanishing, 8
) {
    internal static bool PreventsDeathDrop(ItemStack item) =>
        item.GetEnchantmentLevel(EnchantmentPalette.Vanishing) > 0;
}
