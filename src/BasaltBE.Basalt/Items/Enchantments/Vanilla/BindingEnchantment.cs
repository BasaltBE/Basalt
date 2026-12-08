using BasaltBE.Basalt.Entities;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class BindingEnchantment() : Enchantment(
    "minecraft:binding", 1, static item => item.ArmorSlot is not null, (short)EnchantType.CurseOfBinding, 8
) {
    internal static bool PreventsUnequip(Player player, ItemStack item) =>
        player.GameType != GameType.Creative && item.GetEnchantmentLevel(EnchantmentPalette.Binding) > 0;
}
