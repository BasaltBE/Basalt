using BasaltBE.Basalt.Entities.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Types;

internal struct EnchantHurtContext(EntityDamageCause cause, float damage) {
    internal readonly EntityDamageCause Cause = cause;
    internal float Damage = damage;
    internal int ProtectionPoints;

    internal readonly float GetReducedDamage() => Damage * (1 - Math.Clamp(ProtectionPoints, 0, 20) / 25f);
}
