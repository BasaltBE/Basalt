using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class SilkTouchEnchantment() : Enchantment(
    "minecraft:silk_touch", 1, EnchantmentPalette.IsMiningTool, (short)EnchantType.SilkTouch, 4, "minecraft:fortune"
) {
    internal static void OnBreakBlock(ref EnchantBlockBreakContext context) {
        SilkTouchEnchantment enchantment = EnchantmentPalette.SilkTouch;
        if (enchantment.AppliesTo(context.Tool.Type) && context.Tool.GetEnchantmentLevel(enchantment) > 0) {
            context.SilkTouch = true;
            context.FortuneLevel = 0;
        }
    }
}
