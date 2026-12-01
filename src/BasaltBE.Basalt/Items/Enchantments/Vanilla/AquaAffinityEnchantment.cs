using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class AquaAffinityEnchantment() : Enchantment(
    "minecraft:aqua_affinity", 1, static item => item.ArmorSlot == ArmorSlot.Head, (short)EnchantType.AquaAffinity, 2
) {
    internal static void OnMineBlock(ItemStack item, ref EnchantMiningContext context) {
        AquaAffinityEnchantment enchantment = EnchantmentPalette.AquaAffinity;
        if (enchantment.AppliesTo(item.Type))
            context.SubmergedMultiplier *= 1 + item.GetEnchantmentLevel(enchantment) * 4f;
    }
}
