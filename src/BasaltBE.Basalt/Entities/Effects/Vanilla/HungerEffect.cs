using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class HungerEffect() : Effect("minecraft:hunger", 17) {
    public override void OnTick(EffectContext context) =>
        context.Entity.GetTrait<PlayerHungerTrait>()?.AddExhaustion(0.1f * context.Level);
}
