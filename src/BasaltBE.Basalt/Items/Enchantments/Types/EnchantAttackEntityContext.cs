using BasaltBE.Basalt.Entities;

namespace BasaltBE.Basalt.Items.Enchantments.Types;

internal struct EnchantAttackEntityContext(ItemStack item, Entity target) {
    internal readonly ItemStack Item = item;
    internal readonly Entity Target = target;
    internal float DamageBonus;
    internal float TargetDamageBonus;
    internal int IgnitionTicks;
    internal int Knockback;
}
