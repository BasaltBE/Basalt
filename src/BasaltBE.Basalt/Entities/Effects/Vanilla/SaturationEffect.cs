using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class SaturationEffect() : InstantEffect("minecraft:saturation", 23) {
    internal override bool ApplyInstant(EffectContext context, float potency = 1, Entity? source = null) =>
        context.Entity.GetTrait<PlayerHungerTrait>()?.RestoreFood(context.Level, context.Level * 2) == true;
}
