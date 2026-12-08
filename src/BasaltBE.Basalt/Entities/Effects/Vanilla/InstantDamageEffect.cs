using BasaltBE.Basalt.Entities.Effects.Types;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class InstantDamageEffect() : InstantEffect("minecraft:instant_damage", 7) {
    internal override bool ApplyInstant(EffectContext context, float potency = 1, Entity? source = null) =>
        InstantHealthEffect.HealOrHarm(context, harmful: true, potency, source);
}
