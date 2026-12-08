using BasaltBE.Basalt.Entities.Types;

namespace BasaltBE.Basalt.Items.Enchantments.Types;

internal struct EnchantShootBowContext(ItemStack bow, ItemStack? arrow, ProjectileLaunchOptions projectile) {
    internal readonly ItemStack Bow = bow;
    internal readonly ItemStack? Arrow = arrow;
    internal readonly ProjectileLaunchOptions Projectile = projectile;
    internal bool ConsumeArrow = true;
}
