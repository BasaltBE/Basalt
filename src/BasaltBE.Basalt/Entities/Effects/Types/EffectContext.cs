namespace BasaltBE.Basalt.Entities.Effects.Types;

public readonly record struct EffectContext(Entity Entity, int Amplifier, int RemainingTicks) {
    public int Level => Amplifier + 1;
}
