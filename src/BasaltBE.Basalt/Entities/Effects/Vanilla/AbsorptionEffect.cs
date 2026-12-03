using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class AbsorptionEffect() : Effect("minecraft:absorption", 22) {
    public override void OnApply(EffectContext context) => context.Entity.GetTrait<EntityHealthTrait>()?.SetAbsorption(4 * context.Level);
    public override void OnRemove(EffectContext context) => context.Entity.GetTrait<EntityHealthTrait>()?.SetAbsorption(0);
    internal override void OnReplace(EffectContext previous, EffectContext next) => OnApply(next);
}
