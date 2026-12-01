using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class SmiteEnchantment() : Enchantment(
    "minecraft:smite", 5, EnchantmentPalette.IsMeleeWeapon, (short)EnchantType.Smite, 2,
    "minecraft:sharpness", "minecraft:bane_of_arthropods"
) {
    internal static void OnAttackEntity(ref EnchantAttackEntityContext context) {
        SmiteEnchantment enchantment = EnchantmentPalette.Smite;
        int level = context.Item.GetEnchantmentLevel(enchantment);
        if (level > 0 && enchantment.AppliesTo(context.Item.Type) &&
            context.Target.Type?.Families is { } families && families.AsSpan().Contains("undead"))
            context.TargetDamageBonus += level * 2.5f;
    }
}
