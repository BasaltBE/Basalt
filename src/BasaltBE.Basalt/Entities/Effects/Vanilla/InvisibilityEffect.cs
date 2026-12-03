using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Basalt.Entities.Enums;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class InvisibilityEffect() : Effect("minecraft:invisibility", 14) {
    public override void OnApply(EffectContext context) => context.Entity.SetFlag(ActorFlag.Invisible, true);
    public override void OnRemove(EffectContext context) => context.Entity.SetFlag(ActorFlag.Invisible, false);
}
