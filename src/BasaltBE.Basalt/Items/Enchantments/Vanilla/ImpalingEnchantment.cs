using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class ImpalingEnchantment() : Enchantment(
    "minecraft:impaling", 5, EnchantmentPalette.IsTrident, (short)EnchantType.Impaling, 2
) {
    internal static void OnAttackEntity(ref EnchantAttackEntityContext context) {
        ImpalingEnchantment enchantment = EnchantmentPalette.Impaling;
        if (!enchantment.AppliesTo(context.Item.Type)) return;

        int level = context.Item.GetEnchantmentLevel(enchantment);
        if (level > 0 && context.Target.SpawnedDimension?.Wet(context.Target) == true)
            context.TargetDamageBonus += level * 2.5f;
    }
}
