using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class RespirationEnchantment() : Enchantment(
    "minecraft:respiration", 3, static item => item.ArmorSlot == ArmorSlot.Head, (short)EnchantType.Respiration, 2
) {
    internal static bool OnAirLoss(ItemStack helmet) {
        if (helmet.Type.ArmorSlot != ArmorSlot.Head) return true;

        int level = helmet.GetEnchantmentLevel(EnchantmentPalette.Respiration);
        return level == 0 || Random.Shared.Next(level + 1) == 0;
    }
}
