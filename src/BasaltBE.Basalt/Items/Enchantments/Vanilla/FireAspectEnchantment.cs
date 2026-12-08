using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class FireAspectEnchantment() : Enchantment(
    "minecraft:fire_aspect", 2, EnchantmentPalette.IsSword, (short)EnchantType.FireAspect, 2
) {
    internal static void OnAttackEntity(ref EnchantAttackEntityContext context) {
        FireAspectEnchantment enchantment = EnchantmentPalette.FireAspect;
        if (enchantment.AppliesTo(context.Item.Type))
            context.IgnitionTicks = Math.Max(context.IgnitionTicks, context.Item.GetEnchantmentLevel(enchantment) * 80);
    }
}
