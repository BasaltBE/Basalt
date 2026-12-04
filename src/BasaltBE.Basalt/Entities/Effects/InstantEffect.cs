using BasaltBE.Basalt.Entities.Effects.Types;

namespace BasaltBE.Basalt.Entities.Effects;

internal abstract class InstantEffect(string identifier, int bedrockId) : Effect(identifier, bedrockId) {
    internal abstract bool ApplyInstant(EffectContext context, float potency = 1, Entity? source = null);
}
