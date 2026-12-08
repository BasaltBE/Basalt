using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class PowerEnchantment() : Enchantment(
    "minecraft:power", 5, EnchantmentPalette.IsBow, (short)EnchantType.Power, 1
) {
    internal static void OnShootBow(ref EnchantShootBowContext context) {
        if (!EnchantmentPalette.IsBow(context.Bow.Type)) return;

        int level = context.Bow.GetEnchantmentLevel(EnchantmentPalette.Power);
        if (level > 0) context.Projectile.Damage += level * 0.5f + 0.5f;
    }
}
