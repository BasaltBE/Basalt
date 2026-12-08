using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Events.Entities;
using BasaltBE.Basalt.Items.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class ThornsEnchantment() : Enchantment(
    "minecraft:thorns", 3, static item => item.ArmorSlot is not null, (short)EnchantType.Thorns, 4
) {
    internal static void OnHurt(ItemStack item, EntityHurtEvent hurt) {
        if (hurt.Cause is not (EntityDamageCause.Entity or EntityDamageCause.Projectile or EntityDamageCause.Explosion) ||
            hurt.Source is not { Dead: false, SpawnedDimension: { } dimension } attacker ||
            ReferenceEquals(attacker, hurt.Entity) || dimension != hurt.Entity.SpawnedDimension ||
            attacker.GetTrait<EntityHealthTrait>() is not { } health)
            return;

        ThornsEnchantment enchantment = EnchantmentPalette.Thorns;
        if (!enchantment.AppliesTo(item.Type)) return;

        int level = item.GetEnchantmentLevel(enchantment);
        if (level <= 0 || Random.Shared.NextSingle() >= level * 0.15f) return;

        health.ApplyDamage(1 + Random.Shared.NextSingle() * 4, EntityDamageCause.Thorns, hurt.Entity);
        item.DamageDurability(2, DurabilityCause.Hurt);
    }
}
