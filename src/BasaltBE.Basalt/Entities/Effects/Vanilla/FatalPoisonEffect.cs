using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class FatalPoisonEffect() : Effect("minecraft:fatal_poison", 25) {
    public override void OnTick(EffectContext context) {
        int interval = Math.Max(1, 25 >> Math.Min(context.Amplifier, 5));
        if (context.RemainingTicks % interval == 0)
            context.Entity.GetTrait<EntityHealthTrait>()?.ApplyDamage(1, EntityDamageCause.Poison);
    }
}
