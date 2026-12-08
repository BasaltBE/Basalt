using BasaltBE.Basalt.Entities.Effects.Types;
using BasaltBE.Protocol.Types;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class SlownessEffect() : Effect("minecraft:slowness", 2) {
    public override void OnApply(EffectContext context) {
        context.Entity.Attributes.SetModifier("minecraft:movement", new AttributeModifier {
            Id = Identifier,
            Name = Identifier,
            Amount = -0.15f * context.Level,
            Operation = 2
        });
    }

    public override void OnRemove(EffectContext context) =>
        context.Entity.Attributes.RemoveModifier("minecraft:movement", Identifier);
}
