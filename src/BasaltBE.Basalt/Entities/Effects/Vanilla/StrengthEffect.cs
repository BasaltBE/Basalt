using BasaltBE.Basalt.Entities.Effects.Types;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class StrengthEffect() : Effect("minecraft:strength", 5) {
    public override float ModifyMeleeDamage(EffectContext context, float damage) {
        float scale = MathF.Pow(1.3f, context.Level);
        return Math.Max(0, damage * scale + (scale - 1) / 0.3f);
    }
}
