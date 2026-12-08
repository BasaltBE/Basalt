using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class SharpnessEnchantment() : Enchantment(
    "minecraft:sharpness", 5, EnchantmentPalette.IsMeleeWeapon, (short)EnchantType.Sharpness, 1,
    "minecraft:smite", "minecraft:bane_of_arthropods"
) {
    internal static void OnAttackEntity(ref EnchantAttackEntityContext context) {
        SharpnessEnchantment enchantment = EnchantmentPalette.Sharpness;
        if (enchantment.AppliesTo(context.Item.Type))
            context.DamageBonus += context.Item.GetEnchantmentLevel(enchantment) * 1.25f;
    }
}
