using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Protocol.Enums;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class ProjectileProtectionEnchantment() : Enchantment(
    "minecraft:projectile_protection", 4, static item => item.ArmorSlot is not null, (short)EnchantType.ProjectileProtection, 1,
    "minecraft:protection", "minecraft:blast_protection", "minecraft:fire_protection"
) {
    internal static void OnHurt(ItemStack item, ref EnchantHurtContext context) {
        ProjectileProtectionEnchantment enchantment = EnchantmentPalette.ProjectileProtection;
        if (context.Cause is EntityDamageCause.Projectile && enchantment.AppliesTo(item.Type))
            context.ProtectionPoints += item.GetEnchantmentLevel(enchantment) * 2;
    }
}
