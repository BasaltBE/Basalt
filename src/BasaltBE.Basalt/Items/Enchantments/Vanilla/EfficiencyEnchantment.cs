using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class EfficiencyEnchantment() : Enchantment(
    "minecraft:efficiency", 5, static item => EnchantmentPalette.IsMiningTool(item) || item.Identifier == "minecraft:shears",
    (short)EnchantType.Efficiency, 1
) {
    internal static void OnMineBlock(ItemStack item, ref EnchantMiningContext context) {
        EfficiencyEnchantment enchantment = EnchantmentPalette.Efficiency;
        if (context.Speed <= 1 || !enchantment.AppliesTo(item.Type)) return;

        int level = item.GetEnchantmentLevel(enchantment);
        if (level > 0) context.Speed += level * level + 1;
    }
}
