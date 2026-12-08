using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class HealthBoostEffect() : Effect("minecraft:health_boost", 21) {
    public override void OnApply(EffectContext context) => context.Entity.GetTrait<EntityHealthTrait>()?.SetHealthBoost(4 * context.Level);
    public override void OnRemove(EffectContext context) => context.Entity.GetTrait<EntityHealthTrait>()?.SetHealthBoost(0);
    internal override void OnReplace(EffectContext previous, EffectContext next) {
        if (previous.Amplifier != next.Amplifier) OnApply(next);
    }
}
