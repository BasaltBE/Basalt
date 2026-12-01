using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class KnockbackEnchantment() : Enchantment(
    "minecraft:knockback", 2, EnchantmentPalette.IsSword, (short)EnchantType.Knockback, 2
) {
    internal static void OnAttackEntity(ref EnchantAttackEntityContext context) {
        KnockbackEnchantment enchantment = EnchantmentPalette.Knockback;
        if (enchantment.AppliesTo(context.Item.Type))
            context.Knockback += context.Item.GetEnchantmentLevel(enchantment);
    }
}
