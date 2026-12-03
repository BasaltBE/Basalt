using BasaltBE.Basalt.Entities.Effects.Types;

namespace BasaltBE.Basalt.Entities.Effects;

public abstract class Effect {
    public readonly string Identifier;
    public readonly int BedrockId;

    protected Effect(string identifier, int bedrockId) {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bedrockId);
        Identifier = identifier;
        BedrockId = bedrockId;
    }

    public virtual void OnApply(EffectContext context) { }
    public virtual void OnRemove(EffectContext context) { }
    public virtual void OnTick(EffectContext context) { }
    public virtual float ModifyMeleeDamage(EffectContext context, float damage) => damage;

    internal virtual void OnReplace(EffectContext previous, EffectContext next) {
        if (previous.Amplifier == next.Amplifier) return;

        OnRemove(previous);
        OnApply(next);
    }
}
