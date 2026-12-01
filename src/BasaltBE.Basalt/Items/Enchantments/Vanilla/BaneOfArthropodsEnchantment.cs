using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class BaneOfArthropodsEnchantment() : Enchantment(
    "minecraft:bane_of_arthropods", 5, EnchantmentPalette.IsMeleeWeapon, (short)EnchantType.BaneOfArthropods, 2,
    "minecraft:sharpness", "minecraft:smite"
) {
    internal static void OnAttackEntity(ref EnchantAttackEntityContext context) {
        BaneOfArthropodsEnchantment enchantment = EnchantmentPalette.BaneOfArthropods;
        int level = context.Item.GetEnchantmentLevel(enchantment);
        if (level > 0 && enchantment.AppliesTo(context.Item.Type) &&
            context.Target.Type?.Families is { } families && families.AsSpan().Contains("arthropod"))
            context.TargetDamageBonus += level * 2.5f;
    }
}
