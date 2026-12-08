using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class MendingEnchantment() : Enchantment(
    "minecraft:mending", 1, static item => item.MaxDurability > 0, (short)EnchantType.Mending, 4,
    "minecraft:infinity"
) {
    internal bool CanRepair(ItemStack item) => item.Damage > 0 && item.GetEnchantmentLevel(this) > 0;

    internal static int OnXpPickUp(EnchantXpPickUpContext context) {
        (ItemStack item, int experience) = context;
        int damage = item.Damage;
        int repaired = (int)Math.Min((long)experience * 2, damage);
        item.SetDamage(damage - repaired);
        return experience - repaired / 2;
    }
}
