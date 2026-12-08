using System.Numerics;
using BasaltBE.Basalt.Entities;
using BasaltBE.Basalt.Entities.Traits;
using BasaltBE.Basalt.Items.Enchantments.Types;
using BasaltBE.Basalt.Worlds.Dimensions;
using BasaltBE.Protocol.Enums;
using BasaltBE.Protocol.Packets;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Items.Enchantments.Vanilla;

internal sealed class PunchEnchantment() : Enchantment(
    "minecraft:punch", 2, EnchantmentPalette.IsBow, (short)EnchantType.Punch, 2
) {
    internal static void OnShootBow(ref EnchantShootBowContext context) {
        if (!EnchantmentPalette.IsBow(context.Bow.Type)) return;

        context.Projectile.Knockback = context.Bow.GetEnchantmentLevel(EnchantmentPalette.Punch);
    }

    internal static void OnArrowHit(Dimension dimension, Entity target, Vector3 velocity, float knockback) {
        if (knockback <= 0 || target.GetTrait<EntityMovementTrait>() is not { } movement) return;

        float length = MathF.Sqrt(velocity.X * velocity.X + velocity.Z * velocity.Z);
        float resistance = Math.Clamp(target.Attributes.Get("minecraft:knockback_resistance")?.Current ?? 0, 0, 1);
        if (length <= 0 || resistance >= 1) return;

        float scale = knockback * 0.6f * (1 - resistance) / length;
        Vector3 previous = movement.CombatMotion;
        movement.ApplyCombatMotion(dimension, new SetActorMotionPacket {
            TargetRuntimeId = target.RuntimeId,
            Motion = new Vec3 {
                X = previous.X + velocity.X * scale,
                Y = previous.Y + 0.1f,
                Z = previous.Z + velocity.Z * scale
            }
        });
    }
}
