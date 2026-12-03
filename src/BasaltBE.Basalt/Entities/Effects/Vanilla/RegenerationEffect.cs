using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class RegenerationEffect() : Effect("minecraft:regeneration", 10) {
    public override void OnTick(EffectContext context) {
        int interval = Math.Max(1, 50 >> Math.Min(context.Amplifier, 6));
        if (context.RemainingTicks % interval == 0) context.Entity.GetTrait<EntityHealthTrait>()?.Heal(1);
    }
}
