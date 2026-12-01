using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class LootingEnchantment() : Enchantment(
    "minecraft:looting", 3, EnchantmentPalette.IsSword, (short)EnchantType.Looting, 2
) {
    internal static int OnKill(ItemStack? item) {
        LootingEnchantment enchantment = EnchantmentPalette.Looting;
        return item is not null && enchantment.AppliesTo(item.Type)
            ? Math.Min(item.GetEnchantmentLevel(enchantment), enchantment.MaximumLevel)
            : 0;
    }
}
