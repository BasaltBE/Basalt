using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class FlameEnchantment() : Enchantment(
    "minecraft:flame", 1, EnchantmentPalette.IsBow, (short)EnchantType.Flame, 4
) {
    internal static void OnShootBow(ref EnchantShootBowContext context) {
        if (!EnchantmentPalette.IsBow(context.Bow.Type)) return;

        if (context.Bow.GetEnchantmentLevel(EnchantmentPalette.Flame) > 0)
            context.Projectile.FireTicks = 100;
    }
}
