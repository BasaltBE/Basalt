using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Enums;
using BasaltBE.Basalt.Entities.Traits;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class WitherEffect() : Effect("minecraft:wither", 20) {
    public override void OnTick(EffectContext context) {
        int interval = Math.Max(1, 40 >> context.Amplifier);
        if (context.RemainingTicks % interval == 0)
            context.Entity.GetTrait<EntityHealthTrait>()?.ApplyDamage(1, EntityDamageCause.Wither);
    }
}
