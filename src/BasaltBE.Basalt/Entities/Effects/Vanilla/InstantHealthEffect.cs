using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class InstantHealthEffect() : InstantEffect("minecraft:instant_health", 6) {
    internal override bool ApplyInstant(EffectContext context) => HealOrHarm(context, harmful: false);

    internal static bool HealOrHarm(EffectContext context, bool harmful) {
        if (context.Entity.GetTrait<EntityHealthTrait>() is not { } health) return false;

        bool undead = context.Entity.Type?.Families is { } families && families.AsSpan().Contains("undead");
        return harmful != undead
            ? health.ApplyDamage(MathF.ScaleB(6, context.Amplifier), EntityDamageCause.Magic)
            : health.Heal(MathF.ScaleB(4, context.Amplifier));
    }
}
