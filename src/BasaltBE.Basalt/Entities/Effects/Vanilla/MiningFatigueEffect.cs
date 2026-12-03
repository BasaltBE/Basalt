namespace BasaltBE.Basalt.Entities.Effects.Vanilla;

internal sealed class MiningFatigueEffect() : Effect("minecraft:mining_fatigue", 4) {
    internal static float MiningMultiplier(int amplifier) => MathF.Pow(0.3f, amplifier + 1);
}
