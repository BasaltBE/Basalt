using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class SoulSpeedEnchantment() : Enchantment(
    "minecraft:soul_speed", 3, static item => item.ArmorSlot == ArmorSlot.Feet, (short)EnchantType.SoulSpeed, 4
) {
    internal static void OnStep(ItemStack boots, string surface) {
        if (surface is not ("minecraft:soul_sand" or "minecraft:soul_soil") ||
            boots.GetEnchantmentLevel(EnchantmentPalette.SoulSpeed) == 0)
            return;

        if (Random.Shared.NextSingle() < 0.04f) boots.DamageDurability(1, DurabilityCause.SoulSpeed);
    }
}
