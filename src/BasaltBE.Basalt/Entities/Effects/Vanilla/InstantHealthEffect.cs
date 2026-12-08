using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class InstantHealthEffect() : InstantEffect("minecraft:instant_health", 6) {
    internal override bool ApplyInstant(EffectContext context, float potency = 1, Entity? source = null) =>
        HealOrHarm(context, harmful: false, potency, source);

    internal static bool HealOrHarm(EffectContext context, bool harmful, float potency, Entity? source) {
        if (context.Entity.GetTrait<EntityHealthTrait>() is not { } health) return false;

        bool undead = context.Entity.Type?.Families is { } families && families.AsSpan().Contains("undead");
        return harmful != undead
            ? health.ApplyDamage(MathF.Floor(MathF.ScaleB(6, context.Amplifier) * potency + 0.5f), EntityDamageCause.Magic, source)
            : health.Heal(MathF.Floor(MathF.ScaleB(4, context.Amplifier) * potency + 0.5f));
    }
}
