using BasaltBE.Basalt.Entities.Effects.Types;

namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class WeaknessEffect() : Effect("minecraft:weakness", 18) {
    public override float ModifyMeleeDamage(EffectContext context, float damage) {
        float scale = MathF.Pow(0.8f, context.Level);
        return Math.Max(0, damage * scale - (1 - scale) * 2.5f);
    }
}
