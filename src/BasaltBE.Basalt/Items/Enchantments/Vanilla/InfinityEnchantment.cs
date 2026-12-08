using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class InfinityEnchantment() : Enchantment(
    "minecraft:infinity", 1, EnchantmentPalette.IsBow, (short)EnchantType.Infinity, 4, "minecraft:mending"
) {
    internal static void OnShootBow(ref EnchantShootBowContext context) {
        if (!EnchantmentPalette.IsBow(context.Bow.Type)) return;

        if (context.Arrow is { Type.Identifier: "minecraft:arrow", Metadata: 0 } &&
            context.Bow.GetEnchantmentLevel(EnchantmentPalette.Infinity) > 0) {
            context.ConsumeArrow = false;
            context.Projectile.Pickup = false;
        }
    }
}
