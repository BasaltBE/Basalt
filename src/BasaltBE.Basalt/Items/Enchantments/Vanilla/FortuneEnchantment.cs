using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class FortuneEnchantment() : Enchantment(
    "minecraft:fortune", 3, EnchantmentPalette.IsMiningTool, (short)EnchantType.Fortune, 2, "minecraft:silk_touch"
) {
    internal static void OnBreakBlock(ref EnchantBlockBreakContext context) {
        FortuneEnchantment enchantment = EnchantmentPalette.Fortune;
        if (enchantment.AppliesTo(context.Tool.Type))
            context.FortuneLevel = Math.Min(context.Tool.GetEnchantmentLevel(enchantment), enchantment.MaximumLevel);
    }
}
